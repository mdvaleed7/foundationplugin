using ETABSv1;
using FoundationDesigner.ETABS;
using System.Security.Cryptography;

namespace FoundationDesigner.ETABS24;

/// <summary>Never launches or opens a model. The caller names the already running process and exact saved EDB.</summary>
public sealed partial class Etabs24CombinationSession
{
    private readonly BoundEtabs24ReactionReader _reader;
    private readonly cSapModel _model;
    private readonly string _expectedPath;
    private Etabs24CombinationSession(cSapModel model,string expectedPath)
    {
        _expectedPath=ValidatePath(expectedPath);
        _model=model ?? throw new ArgumentNullException(nameof(model));
        _reader=new BoundEtabs24ReactionReader(model,_expectedPath);
    }

    public static Etabs24CombinationSession AttachExisting(int processId,string expectedPath)
    {
        _=ValidatePath(expectedPath);
        using var p=System.Diagnostics.Process.GetProcessById(processId);
        if(!string.Equals(p.ProcessName,"ETABS",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The explicit PID is not an ETABS process. No connection opened.");
        cHelper helper=new Helper();
        cOAPI api=helper.GetObjectProcess("CSI.ETABS.API.ETABSObject",processId);
        if(api is null) throw new InvalidOperationException("Could not bind the specified running ETABS process.");
        var connected=new Etabs24CombinationSession(api.SapModel,expectedPath);
        _=connected.CheckedSnapshot();
        return connected;
    }

    // Called only with an already owned/passed publisher model; does not alter it.
    public static Etabs24CombinationSession BindExisting(cSapModel model,string expectedPath) => new(model,expectedPath);

    public EtabsCombinationCatalog ReadCatalog()
    {
        var snapshot=CheckedSnapshot();
        string hash=HashFile();
        int count=0;
        string[] names=[];
        Require(_model.RespCombo.GetNameList(ref count,ref names),"RespCombo.GetNameList");
        if (count<0 || names is null || names.Length!=count ||
            names.Any(string.IsNullOrWhiteSpace) || names.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=count)
            throw new InvalidOperationException("Missing, malformed or ambiguous actual combination catalog.");
        var result=names.Select(n=>ReadCombination(n,snapshot.Locked)).ToArray();
        if(CheckedSnapshot()!=snapshot||!string.Equals(HashFile(),hash,StringComparison.Ordinal))
            throw new InvalidOperationException("Bound model path, lock, version, units or saved file changed during catalog read.");
        return new(snapshot,hash,Array.AsReadOnly(result));
    }

    public EtabsReactionImport Import(EtabsCombinationCatalog reviewed, IReadOnlyList<EtabsCombinationAssignment> choices,
        string exactJointId)=>ImportMany(reviewed,choices,new[]{exactJointId});

    private EtabsReactionImport ImportMany(EtabsCombinationCatalog reviewed,IReadOnlyList<EtabsCombinationAssignment> choices,IReadOnlyList<string> joints)
    {
        // Repeat source/catalog gates at import time. Exact order is part of source audit.
        var now=ReadCatalog();
        if(now.Model!=reviewed.Model||now.ModelSha256!=reviewed.ModelSha256||
            !now.Combinations.Select(Describe).SequenceEqual(reviewed.Combinations.Select(Describe),StringComparer.Ordinal))
            throw new InvalidOperationException("ETABS combination catalog, results selection or saved source changed. Reload and review.");
        var requests=EtabsExplicitAssignments.Build(now,choices);
        var result=new ReadOnlyReactionImporter(_reader).Import(_expectedPath,joints,requests);
        if(CheckedSnapshot()!=now.Model||HashFile()!=now.ModelSha256)
            throw new InvalidOperationException("Bound model or saved file changed during import; no results returned.");
        return result;
    }

    public BoundFootingSource ImportFootingSource(EtabsCombinationCatalog reviewed, IReadOnlyList<EtabsCombinationAssignment> choices,
        string exactJointId)
    {
        var imported=Import(reviewed,choices,exactJointId);
        double x=0,y=0,z=0;
        Require(_model.PointObj.GetCoordCartesian(exactJointId, ref x, ref y, ref z, "Global"),"PointObj.GetCoordCartesian");
        double scale=imported.Model.Units switch { "kN_m_C" or "N_m_C" => 1, "kN_cm_C" or "N_cm_C" => .01, _=>.001 };
        if(!double.IsFinite(x*scale)||!double.IsFinite(y*scale)||!double.IsFinite(z*scale)||
            CheckedSnapshot()!=imported.Model||HashFile()!=reviewed.ModelSha256)
            throw new InvalidOperationException("Joint location or bound source could not be verified.");
        return new(reviewed,new(exactJointId,x*scale,y*scale,z*scale),imported);
    }

    public MultiRaftHandoff.Source ImportMultiRaftSource(EtabsCombinationCatalog reviewed,
        IReadOnlyList<EtabsCombinationAssignment> choices,IReadOnlyList<string> exactJointIds)
    {
        if(exactJointIds is null||exactJointIds.Count is <2 or >25||exactJointIds.Any(string.IsNullOrWhiteSpace)||
            exactJointIds.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=exactJointIds.Count)
            throw new ArgumentException("Select 2-25 exact distinct support joint IDs.");
        var imported=ImportMany(reviewed,choices,exactJointIds);
        double scale=imported.Model.Units switch {"kN_m_C" or "N_m_C"=>1,"kN_cm_C" or "N_cm_C"=>.01,_=>.001};
        var joints=new List<EtabsJointLocation>();
        foreach(string joint in exactJointIds)
        {
            double x=0,y=0,z=0;
            Require(_model.PointObj.GetCoordCartesian(joint,ref x,ref y,ref z,"Global"),"PointObj.GetCoordCartesian");
            if(!double.IsFinite(x*scale)||!double.IsFinite(y*scale)||!double.IsFinite(z*scale))
                throw new InvalidOperationException("Nonfinite support coordinates.");
            joints.Add(new(joint,x*scale,y*scale,z*scale));
        }
        if(CheckedSnapshot()!=imported.Model||HashFile()!=reviewed.ModelSha256)
            throw new InvalidOperationException("Source model changed during multi-joint coordinate read.");
        var fresh=ReadCatalog();
        if(fresh.Model!=reviewed.Model||fresh.ModelSha256!=reviewed.ModelSha256||
            !fresh.Combinations.Select(Describe).SequenceEqual(reviewed.Combinations.Select(Describe),StringComparer.Ordinal))
            throw new InvalidOperationException("Source catalog changed during multi-joint coordinate read.");
        return new(reviewed,joints.AsReadOnly(),imported);
    }

    private static string Describe(EtabsDefinedCombination c) =>
        System.Text.Json.JsonSerializer.Serialize(c);

    private EtabsDefinedCombination ReadCombination(string name,bool locked)
    {
        bool selected=false;
        bool? selection=_model.Results.Setup.GetComboSelectedForOutput(name,ref selected)==0?selected:null;
        int code=-1;
        if(_model.RespCombo.GetTypeCombo(name,ref code)!=0)
            return new(name,null,selection,CombinationAvailability.Unreadable,Array.Empty<EtabsLoadTerm>());
        int count=0;
        eCNameType[] kinds=[];
        string[] cases=[];
        double[] factors=[];
        if(_model.RespCombo.GetCaseList(name,ref count,ref kinds,ref cases,ref factors)!=0||
            count<1||kinds is null||cases is null||factors is null||kinds.Length!=count||cases.Length!=count||
            factors.Length!=count||cases.Any(string.IsNullOrWhiteSpace)||factors.Any(v=>!double.IsFinite(v)))
            return new(name,code,selection,CombinationAvailability.Unreadable,Array.Empty<EtabsLoadTerm>());
        var terms=Array.AsReadOnly(Enumerable.Range(0,count).Select(i=>new EtabsLoadTerm(cases[i],kinds[i].ToString(),factors[i])).ToArray());
        var availability=code!=0?CombinationAvailability.UnsupportedType:
            kinds.Any(k=>k!=eCNameType.LoadCase)||cases.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=count||factors.All(f=>f==0)?
                CombinationAvailability.UnsupportedTerms:
            !locked?CombinationAvailability.ModelNotLocked:
            selection is null?CombinationAvailability.Unreadable:
            selection==false?CombinationAvailability.NotOutputSelected:
            _reader.IsFinishedLinearSourceSelected(new(name,EtabsResultKind.LinearAdditiveCombination,FoundationDesigner.Core.Models.LoadCombinationType.Service))
                ?CombinationAvailability.Ready:CombinationAvailability.CasesIncomplete;
        return new(name,code,selection,availability,terms);
    }
    private EtabsModelSnapshot CheckedSnapshot()
    {
        var s=_reader.ReadSnapshot();
        if(!Version.TryParse(s.ProductVersion,out var v)||v.Major!=24||
            s.Units is not ("kN_m_C" or "kN_mm_C" or "kN_cm_C" or "N_m_C" or "N_mm_C" or "N_cm_C"))
            throw new InvalidOperationException("Use the exact saved ETABS 24 model in supported SI present units. No settings were changed.");
        return s;
    }
    private string HashFile()
    {
        using var f=File.Open(_expectedPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();
    }
    private static string ValidatePath(string path)
    {
        if(string.IsNullOrWhiteSpace(path)||!Path.IsPathFullyQualified(path)||
            !string.Equals(Path.GetExtension(path),".edb",StringComparison.OrdinalIgnoreCase)||!File.Exists(path))
            throw new ArgumentException("Supply the exact absolute path of an existing saved ETABS EDB; no model will be opened.");
        return Path.GetFullPath(path);
    }
    private static void Require(int result,string call)
    {
        if(result!=0) throw new InvalidOperationException($"ETABS {call} returned {result}. No data imported.");
    }
}
