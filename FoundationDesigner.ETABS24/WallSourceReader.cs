using ETABSv1;
using FoundationDesigner.ETABS;
namespace FoundationDesigner.ETABS24;
public sealed partial class Etabs24CombinationSession
{
    // Only one rectangular vertical wall area, two exclusive lower support nodes, no shared-wall/column transfer ambiguity.
    public EtabsObservedWall.Source ImportExclusiveWallSource(EtabsCombinationCatalog reviewed,IReadOnlyList<EtabsCombinationAssignment> choices,string area,string reviewedExclusiveTransfer)
    {
        if(string.IsNullOrWhiteSpace(area)||string.IsNullOrWhiteSpace(reviewedExclusiveTransfer))throw new ArgumentException("Exact area identity and reviewed load separation required.");
        var initial=ReadCatalog();if(initial.Model!=reviewed.Model||initial.ModelSha256!=reviewed.ModelSha256||!initial.Model.Locked)throw new InvalidOperationException("Source changed or not locked.");
        double scale=initial.Model.Units switch{"kN_m_C" or "N_m_C"=>1,"kN_cm_C" or "N_cm_C"=>.01,_=>.001};
        eAreaDesignOrientation orientation=0;Require(_model.AreaObj.GetDesignOrientation(area,ref orientation),"Wall area orientation");if(orientation!=eAreaDesignOrientation.Wall)throw new ArgumentException("Selected area is not a wall.");
        bool opening=false;Require(_model.AreaObj.GetOpening(area,ref opening),"Wall opening");if(opening)throw new ArgumentException("Openings unsupported.");
        int n=0;string[] names=[];Require(_model.AreaObj.GetPoints(area,ref n,ref names),"Wall corner points");if(n!=4||names.Length!=4||names.Distinct().Count()!=4)throw new ArgumentException("Require exact rectangular vertical wall area.");
        var pts=names.Select(id=>{double x=0,y=0,z=0;Require(_model.PointObj.GetCoordCartesian(id,ref x,ref y,ref z,"Global"),"Wall corner coordinate");return new EtabsJointLocation(id,x*scale,y*scale,z*scale);}).ToArray();
        bool Near(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a-b)<1e-8;
        double low=pts.Min(p=>p.GlobalZM),high=pts.Max(p=>p.GlobalZM);var bottom=pts.Where(p=>Near(p.GlobalZM,low)).OrderBy(p=>p.GlobalXM).ThenBy(p=>p.GlobalYM).ToArray();var top=pts.Where(p=>Near(p.GlobalZM,high)).OrderBy(p=>p.GlobalXM).ThenBy(p=>p.GlobalYM).ToArray();
        if(bottom.Length!=2||top.Length!=2||high-low<=1e-8||!bottom.Zip(top,(a,b)=>Near(a.GlobalXM,b.GlobalXM)&&Near(a.GlobalYM,b.GlobalYM)).All(x=>x)||
            !(Near(bottom[0].GlobalXM,bottom[1].GlobalXM)^Near(bottom[0].GlobalYM,bottom[1].GlobalYM)))throw new ArgumentException("Only straight axis-aligned vertical solid rectangular wall area.");
        string prop="",pier="",mat="",memo="",guid="";int color=0;double t=0;eWallPropType wall=0;eShellType shell=0;
        Require(_model.AreaObj.GetProperty(area,ref prop),"Wall section");Require(_model.PropArea.GetWall(prop,ref wall,ref shell,ref mat,ref t,ref color,ref memo,ref guid),"Wall thickness");Require(_model.AreaObj.GetPier(area,ref pier),"Wall pier identity");
        eMatType mt=0;Require(_model.PropMaterial.GetMaterial(mat,ref mt,ref color,ref memo,ref guid),"Wall concrete material");if(mt!=eMatType.Concrete||!double.IsFinite(t)||t<=0||shell is not(eShellType.ShellThin or eShellType.ShellThick))throw new ArgumentException("Unsupported wall section/material.");
        int offN=0;double[] offsets=[];Require(_model.AreaObj.GetOffsets3(area,ref offN,ref offsets),"Wall offsets");if(offN!=4||offsets.Length!=4||offsets.Any(v=>!Near(v*scale,0)))throw new ArgumentException("Actual wall offsets not zero/unambiguous.");
        foreach(var p in bottom){int count=0;int[] types=[],ends=[];string[] objects=[];Require(_model.PointObj.GetConnectivity(p.JointId,ref count,ref types,ref objects,ref ends),"Exclusive wall base connectivity");if(count!=1||objects.Length!=1||objects[0]!=area||types.Length!=1||ends.Length!=1)throw new ArgumentException("Shared support with other wall/frame/object; cannot attribute joint reaction to this wall alone.");}
        var reactions=ImportMany(initial,choices,bottom.Select(x=>x.JointId).ToArray());if(CheckedSnapshot()!=initial.Model||HashFile()!=initial.ModelSha256)throw new InvalidOperationException("ETABS source changed during wall read.");
        var observed=new EtabsObservedWall.Source(initial.ModelSha256,initial.Model,new(area,prop,mat,pier,t*scale,bottom,top,"Exact typed rectangular geometry, zero offsets and exclusive support connectivity"),reactions,reviewedExclusiveTransfer);_=EtabsObservedWall.Prepare(observed);return observed;
    }
}
