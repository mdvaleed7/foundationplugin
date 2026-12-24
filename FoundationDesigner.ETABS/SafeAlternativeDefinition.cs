using System.Globalization;
using System.Diagnostics.CodeAnalysis;

namespace FoundationDesigner.ETABS;

/// <summary>Offline boundary for alternative generator. Inputs are rederived from validated source; no supplied result is trusted.</summary>
public static class SafeAlternativeDefinition
{
    public record Manifest(MultiRaftHandoff.Request Original,ColumnLoadPreview.ColumnSource? Observed,ColumnLoadPreview.Options Options,MultiRaftShear.Layout? ShearMeshLayout=null);
    public record Definition(MultiRaftHandoff.Plan Mesh,ColumnLoadPreview.Result Loads,MultiRaftHandoff.MeshStations? ShearMeshStations=null);
    public record Field(string Key,string Units,bool Importable,string Description);
    public record TableShape(string Key,int Version,IReadOnlyList<Field> Fields);
    public record TableRows(string Key,int Version,string[] Fields,int Rows,string[] Cells);
    public record NativePoint(string Node,string Pattern,double Fz,double Mx,double My,double XDim,double YDim,bool IsWallTransfer=false);
    public const string PointTable="Joint Loads Assignments - Force";
    public const string SlabTable="Slab Property Definitions";
    public static Definition Prepare(Manifest m)
    {
        var alt=ColumnLoadPreview.Create(m.Original,m.Observed,m.Options);var mesh=MultiRaftHandoff.Create(alt.Request);
        MultiRaftHandoff.MeshStations? stations=null;
        if(m.ShearMeshLayout is not null)
        {
            var eligible=MultiRaftShear.Create(mesh,m.ShearMeshLayout).Cuts.Where(c=>c.GeometryEligible).ToArray();
            Need(eligible.Length>0,"No eligible d-cut geometry for mandatory mesh.");
            stations=new(eligible.Where(c=>c.Axis=="X").Select(c=>c.X0).Distinct().Order().ToArray(),
                eligible.Where(c=>c.Axis=="Y").Select(c=>c.Y0).Distinct().Order().ToArray());
            alt=ColumnLoadPreview.Create(m.Original,m.Observed,m.Options,stations);mesh=MultiRaftHandoff.Create(alt.Request,stations);
            Need(stations.X.All(x=>mesh.Nodes.Any(n=>n.X==x))&&stations.Y.All(y=>mesh.Nodes.Any(n=>n.Y==y)),"Mandatory d-cut mesh lines missing.");
        }
        Need(alt.Cases.Count==mesh.Cases.Count&&alt.Cases.Select(c=>c.SafeCase).SequenceEqual(mesh.Cases.Select(c=>c.SafeCase)),"Case roster mismatch.");
        foreach(var c in alt.Cases)
        {
            bool point=m.Options.Method==ColumnLoadPreview.LoadMethod.PointForceAndMoment;
            Need(c.PointLoads.Count==(point?alt.Footprints.Count:0)&&c.PointLoads.Select(p=>p.NodeId).Distinct().Count()==c.PointLoads.Count,"Duplicate or missing point transfer.");
            foreach(var pt in c.PointLoads)
            {
                var f=alt.Footprints.Single(x=>x.Joint==pt.Joint);var node=mesh.Nodes.Single(n=>n.Id==pt.NodeId);
                Need(Close(f.X,pt.X)&&Close(f.Y,pt.Y)&&Close(node.X,pt.X)&&Close(node.Y,pt.Y)&&pt.PunchingDimensionX>0&&pt.PunchingDimensionY>0&&
                    Close(f.LengthX,pt.PunchingDimensionX)&&Close(f.WidthY,pt.PunchingDimensionY),"Invalid exact point footprint/geometry.");
            }
            if(point)
            {
                double q=alt.Request.AdditionalPressures.Single(x=>x.Combination==c.SourceCase&&x.LimitState==c.LimitState).AdditionalDownwardKpa;
                Need(c.PanelPressures.Count==mesh.Panels.Count&&c.PanelPressures.All(x=>Close(x.DownwardKpa,q)),"Point mode must retain only independent uniform area pressure.");
            }
        }
        var expected=m.Options.Zone==ColumnLoadPreview.StiffZone.None?[]:mesh.Panels.Where(x=>x.SupportJoint is not null).Select(x=>x.Id).ToArray();
        Need(alt.StiffZonePanels.Select(x=>x.Id).SequenceEqual(expected),"Stiff footprint does not align exact existing shell panels.");
        return new(mesh,alt,stations);
    }
    public static void VerifySchema(TableShape schema)
    {
        if(schema is null||schema.Fields is null||schema.Fields.Select(f=>f.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=schema.Fields.Count)
            throw new ArgumentException("Malformed schema.");
        if(schema.Key==PointTable)
        {
            Need(schema.Version==1,"Wrong point table version.");
            foreach(var k in new[]{"UniqueName","LoadPattern","FX","FY","FZ","MX","MY","MZ","XDim","YDim","GUID"})
            {
                var f=schema.Fields.Single(x=>x.Key==k);
                Need(f.Importable&&f.Units==(k is "FX" or "FY" or "FZ"?"kN":k is "MX" or "MY" or "MZ"?"kN-m":k is "XDim" or "YDim"?"m":""),"Unqualified point field/units "+k);
            }
        }
        else if(schema.Key==SlabTable)
        {
            Need(schema.Version==2,"Wrong slab table version.");
            foreach(var k in new[]{"Name","ModelType","PropType","Material","Thickness","MMod","WMod","GUID"})
            {
                var f=schema.Fields.Single(x=>x.Key==k);
                Need(f.Importable&&(k!="Thickness"||f.Units=="m")&&(k!="PropType"||f.Description.Contains("Stiff",StringComparison.Ordinal)),"Unqualified slab schema "+k);
            }
        }
        else throw new ArgumentException("Unqualified native table.");
    }
    static string[][] ReadRows(TableRows t)
    {
        Need(t.Fields is not null&&t.Cells is not null&&t.Fields.Distinct(StringComparer.OrdinalIgnoreCase).Count()==t.Fields.Length&&t.Rows>=0&&
            (long)t.Rows*t.Fields.Length==t.Cells.LongLength,"Malformed editable table rows.");
        return Enumerable.Range(0,t.Rows).Select(i=>t.Cells.Skip(i*t.Fields.Length).Take(t.Fields.Length).ToArray()).ToArray();
    }
    static int Index(TableRows t,string k){int i=Array.IndexOf(t.Fields,k);Need(i>=0,"Missing exact field "+k);return i;}
    static string Val(TableRows t,string[] r,string k)=>r[Index(t,k)];
    static double Num(TableRows t,string[] r,string k)=>double.Parse(Val(t,r,k),CultureInfo.InvariantCulture);
    static string F(double x)=>x.ToString("G17",CultureInfo.InvariantCulture);
    static void ValidatePoint(NativePoint p)
    {
        Need(!string.IsNullOrWhiteSpace(p.Node)&&!string.IsNullOrWhiteSpace(p.Pattern)&&Finite(p.Fz,p.Mx,p.My,p.XDim,p.YDim)&&(p.IsWallTransfer?p.XDim==0&&p.YDim==0:p.XDim>0&&p.YDim>0),"Missing/invalid point dimensions or loads.");
    }
    static void ForceCheck(TableRows t,string[] r,NativePoint p)
    {
        ValidatePoint(p);
        Need(Close(Num(t,r,"FX"),0)&&Close(Num(t,r,"FY"),0)&&Close(Num(t,r,"MZ"),0)&&Close(Num(t,r,"FZ"),p.Fz)&&
            Close(Num(t,r,"MX"),p.Mx)&&Close(Num(t,r,"MY"),p.My),"Native typed point load row mismatch.");
    }
    public static TableRows SetPointDimensions(TableRows t,IReadOnlyList<NativePoint> expected)
    {
        Need(t.Key==PointTable&&t.Version==1&&expected.Select(p=>(p.Node,p.Pattern)).Distinct().Count()==expected.Count,"Wrong table or duplicate point load.");
        var rows=ReadRows(t);Need(rows.Length==expected.Count,"Exact fresh generator point-row roster differs.");
        foreach(var p in expected)
        {
            var row=rows.Single(r=>Val(t,r,"UniqueName")==p.Node&&Val(t,r,"LoadPattern")==p.Pattern);
            ForceCheck(t,row,p);row[Index(t,"XDim")]=F(p.XDim);row[Index(t,"YDim")]=F(p.YDim);
        }
        return t with{Cells=rows.SelectMany(x=>x).ToArray()};
    }
    public static void VerifyPointDimensions(TableRows t,IReadOnlyList<NativePoint> expected)
    {
        _=SetPointDimensions(t,expected);var rr=ReadRows(t);
        foreach(var row in rr)
        {
            var p=expected.Single(p=>Val(t,row,"UniqueName")==p.Node&&Val(t,row,"LoadPattern")==p.Pattern);
            Need(Close(Num(t,row,"XDim"),p.XDim)&&Close(Num(t,row,"YDim"),p.YDim),"Native point dimension readback differs.");
        }
    }
    public static TableRows AppendStiff(TableRows t,string oldName,string newName,string newGuid)
    {
        Need(t.Key==SlabTable&&t.Version==2&&Guid.TryParse(newGuid,out _),"Wrong slab table/new GUID.");
        var rows=ReadRows(t);var basis=rows.Single(r=>Val(t,r,"Name")==oldName);
        Need(!rows.Any(r=>Val(t,r,"Name")==newName||Val(t,r,"GUID")==newGuid)&&Val(t,basis,"PropType")=="Mat"&&Val(t,basis,"ModelType")=="Shell-Thick",
            "Expected unique baseline physical mat definition.");
        Need(Num(t,basis,"Thickness")>0&&Close(Num(t,basis,"MMod"),1)&&Close(Num(t,basis,"WMod"),1),"Unsupported physical mat modifiers.");
        var add=(string[])basis.Clone();add[Index(t,"Name")]=newName;add[Index(t,"PropType")]="Stiff";add[Index(t,"GUID")]=newGuid;
        return t with{Rows=t.Rows+1,Cells=rows.Append(add).SelectMany(x=>x).ToArray()};
    }
    public static void VerifyStiff(TableRows t,string basisName,string stiffName)
    {
        var r=ReadRows(t);var a=r.Single(x=>Val(t,x,"Name")==basisName);var b=r.Single(x=>Val(t,x,"Name")==stiffName);
        Need(Val(t,b,"PropType")=="Stiff"&&Val(t,a,"PropType")=="Mat","Native stiff/mat enum changed.");
        foreach(var k in new[]{"ModelType","Material","Thickness","MMod","WMod","f11Mod","f22Mod","f12Mod","m11Mod","m22Mod","m12Mod","v13Mod","v23Mod"})
            Need(Val(t,a,k)==Val(t,b,k),"Stiff material/thickness or modifiers differ: "+k);
        Need(Num(t,b,"Thickness")>0&&Close(Num(t,b,"MMod"),1)&&Close(Num(t,b,"WMod"),1),"Stiff physical values changed.");
    }
    static bool Finite(params double[] x)=>x.All(double.IsFinite);
    public static bool Close(double a,double b)=>Finite(a,b)&&Math.Abs(a-b)<=1e-7*Math.Max(1,Math.Max(Math.Abs(a),Math.Abs(b)));
    static void Need([DoesNotReturnIf(false)] bool b,string why){if(!b)throw new ArgumentException(why);}
}
