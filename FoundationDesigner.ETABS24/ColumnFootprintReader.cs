using ETABSv1;
using FoundationDesigner.ETABS;
namespace FoundationDesigner.ETABS24;

public sealed partial class Etabs24CombinationSession
{
    public ColumnLoadPreview.ColumnSource ReadColumnFootprints(EtabsCombinationCatalog reviewed,IReadOnlyList<string> exactJointIds)
    {
        if(exactJointIds is null||exactJointIds.Count is <2 or >25||exactJointIds.Any(string.IsNullOrWhiteSpace)||
            exactJointIds.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=exactJointIds.Count)throw new ArgumentException("Select exact distinct support joints.");
        var initial=ReadCatalog();
        if(initial.Model!=reviewed.Model||initial.ModelSha256!=reviewed.ModelSha256||!initial.Model.Locked)
            throw new InvalidOperationException("Require unchanged reviewed locked ETABS source.");
        double scale=initial.Model.Units switch{"kN_m_C" or "N_m_C"=>1,"kN_cm_C" or "N_cm_C"=>.01,_=>.001};
        var result=exactJointIds.Select(j=>ReadColumn(j,scale)).ToArray();
        if(CheckedSnapshot()!=initial.Model||HashFile()!=initial.ModelSha256)
            throw new InvalidOperationException("Source changed during column read.");
        return new(initial.ModelSha256,result);
    }
    private ColumnLoadPreview.ColumnRead ReadColumn(string joint,double scale)
    {
        double x=0,y=0,z=0,ox=0,oy=0,oz=0,t3=0,t2=0; string frame="",section="",material="";
        double[] axes=[];
        ColumnLoadPreview.ColumnRead Row(string status,string reason)=>new(joint,frame,section,material,x*scale,y*scale,z*scale,
            ox*scale,oy*scale,oz*scale,t3*scale,t2*scale,axes,status,reason);
        try
        {
            Require(_model.PointObj.GetCoordCartesian(joint,ref x,ref y,ref z,"Global"),"PointObj.GetCoordCartesian");
            int n=0;int[] types=[],ends=[];string[] objects=[];
            Require(_model.PointObj.GetConnectivity(joint,ref n,ref types,ref objects,ref ends),"PointObj.GetConnectivity");
            if(n!=1||types.Length!=1||objects.Length!=1||ends.Length!=1||types[0]!=2)
                return Row("NOT_CHECKED","Only a single connected frame at selected support is supported; no ambiguous wall/beam/multiple-member guess.");
            frame=objects[0];eFrameDesignOrientation orient=default;
            Require(_model.FrameObj.GetDesignOrientation(frame,ref orient),"FrameObj.GetDesignOrientation");
            if(orient!=eFrameDesignOrientation.Column)return Row("NOT_CHECKED","Connected frame is not classified Column.");
            string i="",k="";
            Require(_model.FrameObj.GetPoints(frame,ref i,ref k),"FrameObj.GetPoints");
            if(i==k||(i!=joint&&k!=joint))return Row("NOT_CHECKED","Frame endpoints not bound to selected joint.");
            Require(_model.PointObj.GetCoordCartesian(i==joint?k:i,ref ox,ref oy,ref oz,"Global"),"Opposite column endpoint");
            string auto="";
            Require(_model.FrameObj.GetSection(frame,ref section,ref auto),"FrameObj.GetSection");
            if(!string.IsNullOrWhiteSpace(auto)||string.IsNullOrWhiteSpace(section))return Row("NOT_CHECKED","Auto-select or unknown section.");
            eFramePropType type=default;Require(_model.PropFrame.GetTypeOAPI(section,ref type),"PropFrame.GetTypeOAPI");
            if(type!=eFramePropType.Rectangular)return Row("NOT_CHECKED","Non-rectangular/nonprismatic frame section.");
            string file="",notes="",guid="";int color=0;
            Require(_model.PropFrame.GetRectangle(section,ref file,ref material,ref t3,ref t2,ref color,ref notes,ref guid),"PropFrame.GetRectangle");
            eMatType mat=default;Require(_model.PropMaterial.GetMaterial(material,ref mat,ref color,ref notes,ref guid),"PropMaterial.GetMaterial");
            if(mat!=eMatType.Concrete)return Row("NOT_CHECKED","Only concrete rectangular columns supported.");
            int cardinal=0;bool mirror2=false,mirror3=false,stiff=false;double[] a=[],b=[];string csys="";
            Require(_model.FrameObj.GetInsertionPoint_1(frame,ref cardinal,ref mirror2,ref mirror3,ref stiff,ref a,ref b,ref csys),"FrameObj.GetInsertionPoint_1");
            if(cardinal!=10||a.Length!=3||b.Length!=3||a.Concat(b).Any(v=>!double.IsFinite(v)||Math.Abs(v*scale)>1e-8))
                return Row("NOT_CHECKED","Non-centroid or offset frame insertion.");
            bool automatic=false;double ea=0,eb=0,rigid=0;
            Require(_model.FrameObj.GetEndLengthOffset(frame,ref automatic,ref ea,ref eb,ref rigid),"FrameObj.GetEndLengthOffset");
            if(!double.IsFinite(ea)||!double.IsFinite(eb)||Math.Abs(ea*scale)>1e-8||Math.Abs(eb*scale)>1e-8)
                return Row("NOT_CHECKED","Frame end offsets need explicit manual geometry review.");
            double angle=0;bool advanced=false;
            Require(_model.FrameObj.GetLocalAxes(frame,ref angle,ref advanced),"FrameObj.GetLocalAxes");
            if(advanced||!double.IsFinite(angle))return Row("NOT_CHECKED","Advanced or unreadable local axes.");
            Require(_model.FrameObj.GetTransformationMatrix(frame,ref axes,true),"FrameObj.GetTransformationMatrix");
            axes=ColumnLoadPreview.NormalizeVendorFrameMatrix(axes);
            if(axes.Length!=9||!double.IsFinite(axes[2])||Math.Abs(axes[2]-(i==joint?1:-1))>1e-8)return Row("NOT_CHECKED","Frame local-1 direction disagrees with endpoints.");
            var row=Row("OBSERVED_RECTANGULAR_COLUMN","Typed readback; vendor matrix normalized to local-axis rows; candidate footprint.");
            _=ColumnLoadPreview.Dimensions(row);
            return row;
        }
        catch(Exception e) when(e is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {return Row("NOT_CHECKED",e.Message);}
    }
}
