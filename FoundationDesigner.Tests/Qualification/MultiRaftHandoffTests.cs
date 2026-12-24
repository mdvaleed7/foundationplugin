using FoundationDesigner.Core.Models;
using FoundationDesigner.ETABS;
using M=FoundationDesigner.ETABS.MultiRaftHandoff;
namespace FoundationDesigner.Tests.Qualification;
public class MultiRaftHandoffTests
{
    private static M.Request Request(bool signed=false)
    {
        var model=new EtabsModelSnapshot("synthetic.edb","24.0.0","kN_m_C",true);
        var catalog=new EtabsCombinationCatalog(model,new string('a',64),new[]{
            new EtabsDefinedCombination("serviceX",0,true,CombinationAvailability.Ready,[new EtabsLoadTerm("Dead","LoadCase",1)]),
            new EtabsDefinedCombination("strengthX",0,true,CombinationAvailability.Ready,[new EtabsLoadTerm("Dead","LoadCase",1.5)])});
        ImportedEtabsReaction R(string joint,string n,LoadCombinationType stage,double p,double mx,double my)
           =>new(new(joint,"E"+joint,n,"Single Value",0,0,0,p,-mx,-my,0,true,true),
              new(n,EtabsResultKind.LinearAdditiveCombination,stage),joint,0,0,p,mx,my,0);
        var rows=new[]{
            R("A","serviceX",LoadCombinationType.Service,signed?-50:200,10,-20),
            R("A","strengthX",LoadCombinationType.Ultimate,signed?-75:300,15,-30),
            R("B","serviceX",LoadCombinationType.Service,300,-5,10),
            R("B","strengthX",LoadCombinationType.Ultimate,450,-7.5,15)};
        var source=new M.Source(catalog,[new("A",-2,0,1),new("B",2,1,1)],new(model,DateTimeOffset.UnixEpoch,rows));
        return new(source,[new("A",1,1,true),new("B",1,1,true)],new(0,0,0,8,6,.6,.4),new(20000,200,true),
            new("M30",25000000,.2,.00001,30),true,"IncludedInSuppliedActions",
            [new("serviceX","SLS",10),new("strengthX","ULS",15)],new("M30","Fe500",500,550,200000,.000012,"Synthetic declared grade only"));
    }
    [Fact]
    public void TwoFinitePatchesPreserveConcurrentSignedActionsAndGlobalEquilibrium()
    {
        var plan=M.Create(Request());
        Assert.Equal("NOT_CHECKED",plan.StructuralDesignStatus);
        var c=plan.Cases[0];Assert.Equal("SLS",c.LimitState);Assert.Equal(1,c.Factor);Assert.True(c.AlreadyCombined);
        Assert.Equal(980,c.VerticalDownKn,8);Assert.Equal(-295,c.MxKnM,8);Assert.Equal(190,c.MyKnM,8);
        Assert.Equal(200,c.SupportTransfers[0].ActualForceKn,8);Assert.Equal(10,c.SupportTransfers[0].ActualMxKnM,8);
        Assert.Equal(-20,c.SupportTransfers[0].ActualMyKnM,8);
        Assert.Equal(300,c.SupportTransfers[1].ActualForceKn,8);
        Assert.Equal(1470,plan.Cases[1].VerticalDownKn,8);
        Assert.Equal(48,plan.Panels.Sum(p=>p.AreaM2),8);
        Assert.Equal(1,plan.Panels.Where(p=>p.SupportJoint=="A").Sum(p=>p.AreaM2),8);
        Assert.Equal(1,plan.Panels.Where(p=>p.SupportJoint=="B").Sum(p=>p.AreaM2),8);
    }
    [Fact]
    public void SignedUpwardAppliedLoadsRemainSignedWithExplicitReviewOnly()
    {
        var r=Request(true);var plan=M.Create(r);
        Assert.Equal(-50,plan.Cases[0].SupportTransfers[0].ActualForceKn,8);
        Assert.Contains(plan.Cases[0].Pressures,p=>p.DownwardKpa<0);
        Assert.Throws<ArgumentException>(()=>M.Create(r with{Footprints=[r.Footprints[0] with{MonolithicSignedTransferReviewed=false},r.Footprints[1]]}));
    }
    [Fact]
    public void LoadEquilibriumIsInvariantToOriginAndMeshRefinement()
    {
        var r=Request();
        var baseline=M.Create(r);
        var shifted=r with{
            Geometry=r.Geometry with {CenterX=10000,CenterY=-20000,ShellZ=50,TargetPanel=.2},
            Source=r.Source with{Joints=r.Source.Joints.Select(j=>j with{
                GlobalXM=j.GlobalXM+10000,GlobalYM=j.GlobalYM-20000,GlobalZM=j.GlobalZM+50}).ToArray()}};
        var other=M.Create(shifted);
        Assert.NotEqual(baseline.Panels.Count,other.Panels.Count);
        for(int i=0;i<baseline.Cases.Count;i++){
            Assert.Equal(baseline.Cases[i].VerticalDownKn,other.Cases[i].VerticalDownKn,7);
            Assert.Equal(baseline.Cases[i].MxKnM,other.Cases[i].MxKnM,7);
            Assert.Equal(baseline.Cases[i].MyKnM,other.Cases[i].MyKnM,7);
            Assert.Equal(baseline.Cases[i].RigidQMinKpa,other.Cases[i].RigidQMinKpa,7);
        }
    }
    [Fact]
    public void RigidScreenNeverLabelsExcessBearingOrNoUpliftAsPass()
    {
        var r=Request();
        Assert.Equal("REVISE_BEARING_SLS",M.Create(r with{Soil=r.Soil with{GrossAllowableKpa=1}}).Cases[0].SlsScreen);
        var uplift=Request(true);
        Assert.Equal("REVISE_NO_UPLIFT_SLS",M.Create(uplift).Cases[0].SlsScreen);
        Assert.Equal("REQUIRES_NONLINEAR_CONTACT_SLS",M.Create(uplift with{Soil=uplift.Soil with{RequireNoUpliftAtSls=false}}).Cases[0].SlsScreen);
    }
    [Fact]
    public void BothStripLayersCoverRaftWithClippedEdgesAndMeshExactEndpoints()
    {
        var r=Request();r=r with {Geometry=r.Geometry with {LengthX=8.25,WidthY=6.4}};
        var p=M.Create(r);
        Assert.Equal(7,p.DesignStrips.Count(s=>s.Layer=="A"));
        Assert.Equal(9,p.DesignStrips.Count(s=>s.Layer=="B"));
        foreach(string layer in new[]{"A","B"})
        {
            var bands=p.DesignStrips.Where(s=>s.Layer==layer).ToArray();
            Assert.Equal(layer=="A"?6.4:8.25,bands.Sum(s=>s.LeftWidthM+s.RightWidthM),8);
            Assert.All(bands,s=>{Assert.True(s.LeftWidthM>0&&s.LeftWidthM+s.RightWidthM<=1+1e-9);
                var a=p.Nodes.Single(n=>n.Id==s.StartNode);var b=p.Nodes.Single(n=>n.Id==s.EndNode);
                Assert.Equal((a.X,a.Y),(s.StartX,s.StartY));Assert.Equal((b.X,b.Y),(s.EndX,s.EndY));});
            for(int i=1;i<bands.Length;i++)Assert.Equal(bands[i-1].BandUpperM,bands[i].BandLowerM,8);
        }
        Assert.Throws<ArgumentException>(()=>M.Create(r with{Grades=r.Grades with{ConcreteGrade="M25"}}));
        Assert.Throws<ArgumentException>(()=>M.Create(r with{Grades=r.Grades with{ReinforcementGrade="Fe415"}}));
        Assert.Throws<ArgumentException>(()=>M.Create(r with{Grades=r.Grades with{FuMpa=400}}));
    }
    [Fact]
    public void UnknownGeometryMissingCaseAndLateralTransferFailClosed()
    {
        var r=Request();
        Assert.Throws<ArgumentException>(()=>M.Create(r with{Footprints=[r.Footprints[0] with{LengthX=12},r.Footprints[1]]}));
        Assert.Throws<ArgumentException>(()=>M.Create(r with{AdditionalPressures=[r.AdditionalPressures[0]]}));
        var rows=r.Source.Import.Reactions.ToArray();
        rows[0]=rows[0] with{FxKn=2,SourceRow=rows[0].SourceRow with{F1=-2}};
        Assert.Throws<ArgumentException>(()=>M.Create(r with{Source=r.Source with{Import=r.Source.Import with{Reactions=rows}}}));
    }
    [Fact]
    public void DirectionalShearGeometryUsesActualLayerDepthAndRequiresConcurrentCut()
    {
        var p=M.Create(Request());
        var layers=new MultiRaftShear.Layout([
            new("X","Bottom",50,0,16,120),new("Y","Bottom",50,16,16,120),
            new("X","Top",50,0,16,120),new("Y","Top",50,16,16,120)],"Synthetic geometry",true);
        var plan=MultiRaftShear.Create(p,layers);
        Assert.Equal(16,plan.Cuts.Count);Assert.Equal(4,plan.Punching.Count);
        var c=plan.Cuts.Single(c=>c.Id=="A:X:Minus:Bottom");
        Assert.Equal(542,c.Dmm,8);Assert.Equal(-3.042,c.X0,8);Assert.True(c.GeometryEligible);
        var y=plan.Cuts.Single(c=>c.Id=="A:Y:Plus:Bottom");
        Assert.Equal(526,y.Dmm,8);Assert.Equal(1.026,y.Y0,8);
        var punch=plan.Punching.First(x=>x.Joint=="A"&&x.Face=="Bottom");
        Assert.Equal(534,punch.Dmm,8);Assert.Equal(6.136,punch.B0m,8);
        Assert.All(plan.Punching,q=>Assert.Equal("NOT_CHECKED",q.Status));
        var boundaries=p.Nodes.Select(n=>n.Y-c.Y0).Distinct().OrderBy(v=>v).ToArray();
        MultiRaftShear.Segment[] Seg(double q)=>boundaries.Zip(boundaries.Skip(1),(a,b)=>new MultiRaftShear.Segment(a,b,q,q)).ToArray();
        var u=p.Cases.Single(x=>x.LimitState=="ULS");
        var demand=new MultiRaftShear.Demand(c.Id,u.SafeCase,"Single Value","kN,m;kN/m",new string('a',64),"Synthetic constant field","Independent 10 x 6",true,true,true,Seg(10),60);
        var r=new FoundationDesigner.Core.Analysis.Is456RaftSectionChecks.OneWayReference(30,.5,.5,3.5,"Verified M30 benchmark",true);
        var result=MultiRaftShear.Compare(p,layers,c,demand,r);
        Assert.Equal("WITHIN_SECTION_ONLY",result.Status);Assert.Equal(60,result.VuKn!.Value,8);
        Assert.Equal(60000d/(6000*542),result.TauMpa!.Value,8);
        Assert.Equal("FAIL_SECTION",MultiRaftShear.Compare(p,layers,c,demand with{Segments=Seg(300),SignedFreeBodyKn=1800},r).Status);
        Assert.Equal("NOT_CHECKED",MultiRaftShear.Compare(p,layers,c,demand with{SignedFreeBodyKn=1000},r).Status);
        Assert.Equal("NOT_CHECKED",MultiRaftShear.Compare(p,layers,c,demand with{SafeCase=p.Cases.Single(x=>x.LimitState=="SLS").SafeCase},r).Status);
        Assert.Equal("NOT_CHECKED",MultiRaftShear.Compare(p,layers,c,demand with{Segments=[new(0,6,10,10)]},r).Status);
        Assert.Equal("NOT_CHECKED",MultiRaftShear.Compare(p,layers,c,demand with{MeshConverged=false},r).Status);
        Assert.DoesNotContain(MultiRaftShear.Create(p,layers with{SolidPrismaticNoOpeningsReviewed=false}).Cuts,c=>c.GeometryEligible);
        Assert.Throws<ArgumentException>(()=>MultiRaftShear.Create(p,layers with{Layers=layers.Layers.Select(l=>l with{BehindCoverMm=0}).ToArray()}));
    }
    [Fact]
    public void ColumnFootprintAndAlternativePointLoadAreExplicitAndEquilibrated()
    {
        var req=Request();var observed=new ColumnLoadPreview.ColumnSource(req.Source.Catalog.ModelSha256,
            [new("A","ColA","R1","M30",-2,0,1,-2,0,3,.8,.6,[0,0,1,1,0,0,0,1,0],"OBSERVED_RECTANGULAR_COLUMN","synthetic"),
             new("B","ColB","R2","M30",2,1,1,2,1,3,.8,.6,[0,0,1,0,1,0,-1,0,0],"OBSERVED_RECTANGULAR_COLUMN","synthetic")]);
        var selections=req.Footprints.Select(f=>new ColumnLoadPreview.Selection(f.JointId,"AutomaticETABS",0,0,"synthetic evidence")).ToArray();
        var point=new ColumnLoadPreview.Options(ColumnLoadPreview.LoadMethod.PointForceAndMoment,ColumnLoadPreview.StiffZone.NativeStiffAreaPendingQualification,selections,"synthetic transfer");
        var p=ColumnLoadPreview.Create(req,observed,point);
        Assert.Equal(.8,p.Footprints[0].LengthX,8);Assert.Equal(.6,p.Footprints[0].WidthY,8);
        Assert.Equal(.6,p.Footprints[1].LengthX,8);Assert.Equal(.8,p.Footprints[1].WidthY,8);
        Assert.False(p.ExistingFinitePatchGeneratorEligible);Assert.NotEmpty(p.StiffZonePanels);
        var s=p.Cases.Single(c=>c.LimitState=="SLS");
        Assert.Equal(-200,s.PointLoads[0].FzKn,8);Assert.Equal(10,s.PointLoads[0].MxKnM,8);Assert.Equal(-20,s.PointLoads[0].MyKnM,8);
        Assert.All(s.PanelPressures,q=>Assert.Equal(10,q.DownwardKpa,8));
        Assert.Equal(980,s.DownKn,8);Assert.Equal(-295,s.MxKnM,8);Assert.Equal(190,s.MyKnM,8);
        var patch=ColumnLoadPreview.Create(req,observed,point with{Method=ColumnLoadPreview.LoadMethod.SignedFinitePatch,Zone=ColumnLoadPreview.StiffZone.None});
        Assert.True(patch.ExistingFinitePatchGeneratorEligible);Assert.All(patch.Cases,c=>Assert.Empty(c.PointLoads));
        Assert.Equal(s.DownKn,patch.Cases[0].DownKn,8);Assert.Equal(s.MxKnM,patch.Cases[0].MxKnM,8);
        Assert.Throws<ArgumentException>(()=>ColumnLoadPreview.Create(req,observed with{SourceModelSha256="other"},point));
        Assert.Throws<ArgumentException>(()=>ColumnLoadPreview.Create(req,observed with{Columns=[observed.Columns[0] with{CenterX=1},observed.Columns[1]]},point));
        Assert.Throws<ArgumentException>(()=>ColumnLoadPreview.Dimensions(observed.Columns[0] with{Axes=[0,0,1,.707,.707,0,-.707,.707,0]}));
        var upward=ColumnLoadPreview.Create(Request(true),observed,point);
        Assert.Equal(50,upward.Cases[0].PointLoads[0].FzKn,8);
    }
    [Fact]
    public void BoundedRaftSizingNeverClaimsSettlementOrSelectsUplift()
    {
        var req=Request();
        var search=MultiRaftSizingPreview.Find(req,new(6,8,5,6,1,25));
        Assert.Equal(6,search.Trials.Count);Assert.NotNull(search.Selected);
        Assert.Equal("PRELIMINARY_ONLY_NOT_APPROVED",search.OverallStatus);
        Assert.Equal("NOT_CHECKED_REQUIRES_NONLINEAR_SAFE_RESULTS",search.SettlementStatus);
        Assert.Equal("serviceX",search.Selected!.GoverningBearingCase);
        Assert.Equal("serviceX",search.Selected.GoverningNoUpliftCase);
        var no=MultiRaftSizingPreview.Find(req with{Soil=req.Soil with{GrossAllowableKpa=1}},new(6,8,5,6,1,25));
        Assert.Null(no.Selected);Assert.Equal("NO_QUALIFIED_PRELIMINARY_TRIAL",no.OverallStatus);
        Assert.Throws<ArgumentException>(()=>MultiRaftSizingPreview.Find(req,new(1,100,1,100,1,25)));
        Assert.Throws<ArgumentException>(()=>MultiRaftSizingPreview.Find(req,new(6,8,5,6,1,0)));
    }
    [Fact]
    public void NativeCutQuadratureSignedFreeBodyRejectsWrongSignsAndMeshBoundary()
    {
        var mesh=new NativeShellCut.Cell("E",10,[new(0,0,0,0,0),new(2,0,20,0,0),new(2,1,20,0,0),new(0,1,0,0,0)]);
        var cut=new MultiRaftShear.Cut("X","A","X","Plus","Bottom",500,1,0,1,1,1,true,"NOT_CHECKED","synthetic");
        var r=NativeShellCut.Integrate(cut,[mesh]);
        Assert.Equal("SINGLE_MESH_EQUILIBRIUM_WITHIN",r.Status);Assert.Equal(10,r.SignedShellKn!.Value,8);Assert.Equal(10,r.FreeBodyKn!.Value,8);
        Assert.Equal("NOT_CHECKED_EQUILIBRIUM",NativeShellCut.Integrate(cut,[mesh with{Corners=mesh.Corners.Select(c=>c with{V13=-c.V13}).ToArray()}]).Status);
        Assert.Equal("NOT_CHECKED",NativeShellCut.Integrate(cut with{X0=0,X1=0},[mesh]).Status);
        var soil=mesh with{Corners=mesh.Corners.Select(c=>c with{SoilUpKpa=2,V13=c.V13*.8}).ToArray()};
        Assert.Equal(8,NativeShellCut.Integrate(cut,[soil]).FreeBodyKn!.Value,8);
        Assert.Throws<ArgumentException>(()=>NativeShellCut.Integrate(cut,[mesh with{Corners=mesh.Corners.Select(c=>c with{SoilUpKpa=-1}).ToArray()}]));
    }
    [Fact]
    public void Etabs24ObservedVendorColumnMatricesRequireTransposeBeforeMapping()
    {
        var a=ColumnLoadPreview.NormalizeVendorFrameMatrix([0,1,0,0,0,1,1,0,0]);
        var b=ColumnLoadPreview.NormalizeVendorFrameMatrix([0,6.123233995736766e-17,-1,0,1,6.123233995736766e-17,1,0,0]);
        var c=new ColumnLoadPreview.ColumnRead("1","QA_C0","QA_RECT","M30",0,0,0,0,0,3,.8,.6,a,"OBSERVED_RECTANGULAR_COLUMN","observed ETABS24");
        Assert.Equal((.8,.6),ColumnLoadPreview.Dimensions(c));Assert.Equal((.6,.8),ColumnLoadPreview.Dimensions(c with{Axes=b}));
    }
    [Fact]
    public void AlternativeManifestAndNativeTableContractsFailClosed()
    {
        var req=Request();var selected=req.Footprints.Select(f=>new ColumnLoadPreview.Selection(f.JointId,"ManualReviewed",f.LengthX,f.WidthY,"fixture")).ToArray();
        var opt=new ColumnLoadPreview.Options(ColumnLoadPreview.LoadMethod.PointForceAndMoment,ColumnLoadPreview.StiffZone.NativeStiffAreaPendingQualification,selected,"fixture");
        var d=SafeAlternativeDefinition.Prepare(new(req,null,opt));
        Assert.Equal(4,d.Loads.Cases.Sum(c=>c.PointLoads.Count));Assert.Equal(2,d.Loads.StiffZonePanels.Sum(p=>p.AreaM2),8);
        Assert.Throws<ArgumentException>(()=>SafeAlternativeDefinition.Prepare(new(req,null,opt with{Footprints=[selected[0] with{ManualX=0},selected[1]]})));
        Assert.Throws<ArgumentException>(()=>SafeAlternativeDefinition.Prepare(new(req,null,opt with{Footprints=[selected[0],selected[0]]})));
        var names=new[]{"UniqueName","LoadPattern","FX","FY","FZ","MX","MY","MZ","XDim","YDim","GUID"};
        var fields=names.Select(k=>new SafeAlternativeDefinition.Field(k,k is "FX" or "FY" or "FZ"?"kN":k is "MX" or "MY" or "MZ"?"kN-m":k is "XDim" or "YDim"?"m":"",true,"fixture")).ToArray();
        var schema=new SafeAlternativeDefinition.TableShape(SafeAlternativeDefinition.PointTable,1,fields);SafeAlternativeDefinition.VerifySchema(schema);
        Assert.Throws<ArgumentException>(()=>SafeAlternativeDefinition.VerifySchema(schema with{Version=2}));
        Assert.Throws<ArgumentException>(()=>SafeAlternativeDefinition.VerifySchema(schema with{Fields=fields.Select(f=>f.Key=="YDim"?f with{Units="mm"}:f).ToArray()}));
        var row=new SafeAlternativeDefinition.TableRows(SafeAlternativeDefinition.PointTable,1,names,1,["N","P","0","0","-200","10","-20","0","0","0",Guid.NewGuid().ToString()]);
        var point=new SafeAlternativeDefinition.NativePoint("N","P",-200,10,-20,.8,.6);
        var updated=SafeAlternativeDefinition.SetPointDimensions(row,[point]);
        Assert.Equal("0.80000000000000004",updated.Cells[8]);SafeAlternativeDefinition.VerifyPointDimensions(updated,[point]);
        Assert.Throws<ArgumentException>(()=>SafeAlternativeDefinition.VerifyPointDimensions(row,[point]));
        Assert.Throws<ArgumentException>(()=>SafeAlternativeDefinition.SetPointDimensions(row,[point with{XDim=0}]));
        Assert.Throws<ArgumentException>(()=>SafeAlternativeDefinition.SetPointDimensions(row,[point,point]));
        Assert.Throws<ArgumentException>(()=>SafeAlternativeDefinition.SetPointDimensions(row,[point with{Fz=200}]));
        string[] slabNames=["Name","ModelType","PropType","Material","Thickness","MMod","WMod","GUID","f11Mod","f22Mod","f12Mod","m11Mod","m22Mod","m12Mod","v13Mod","v23Mod"];
        var mat=new SafeAlternativeDefinition.TableRows(SafeAlternativeDefinition.SlabTable,2,slabNames,1,
            ["MAT","Shell-Thick","Mat","M30","0.6","1","1",Guid.NewGuid().ToString(),"1","1","1","1","1","1","1","1"]);
        var stiff=SafeAlternativeDefinition.AppendStiff(mat,"MAT","STIFF",Guid.NewGuid().ToString());
        Assert.Equal(2,stiff.Rows);SafeAlternativeDefinition.VerifyStiff(stiff,"MAT","STIFF");
        var altered=(string[])stiff.Cells.Clone();altered[slabNames.Length+5]="2";
        Assert.Throws<ArgumentException>(()=>SafeAlternativeDefinition.VerifyStiff(stiff with{Cells=altered},"MAT","STIFF"));
    }
    [Fact]
    public void NativePointCutIncludesSignedPointFreeBodyAndRejectsOnCut()
    {
        var mesh=new NativeShellCut.Cell("E",0,[new(0,0,20,0,0),new(2,0,20,0,0),new(2,1,20,0,0),new(0,1,20,0,0)]);
        var cut=new MultiRaftShear.Cut("X","A","X","Plus","Bottom",500,1,0,1,1,1,true,"NOT_CHECKED","synthetic");
        var pts=new[]{new NativeShellCut.PointApplied("A",.5,.5,20),new NativeShellCut.PointApplied("B",1.5,.5,100)};
        var r=NativeShellCut.Integrate(cut,[mesh],pts);
        Assert.Equal("SINGLE_MESH_EQUILIBRIUM_WITHIN",r.Status);Assert.Equal(20,r.FreeBodyKn!.Value,8);
        Assert.Equal("NOT_CHECKED",NativeShellCut.Integrate(cut,[mesh],[pts[0] with{X=1}]).Status);
        Assert.Equal("NOT_CHECKED_EQUILIBRIUM",NativeShellCut.Integrate(cut,[mesh],[pts[0] with{DownKn=-20}]).Status);
        Assert.Equal("NOT_CHECKED",NativeShellCut.Integrate(cut,[mesh],[pts[0],pts[0]]).Status);
    }
    [Fact]
    public void ReviewedCutStationsPreservePointModeLoadAndMeshAlignedGeometry()
    {
        var req=Request();var selected=req.Footprints.Select(f=>new ColumnLoadPreview.Selection(f.JointId,"ManualReviewed",f.LengthX,f.WidthY,"fixture")).ToArray();
        var opt=new ColumnLoadPreview.Options(ColumnLoadPreview.LoadMethod.PointForceAndMoment,ColumnLoadPreview.StiffZone.NativeStiffAreaPendingQualification,selected,"fixture");
        var layers=new MultiRaftShear.Layout([new("X","Bottom",50,0,16,120),new("Y","Bottom",50,16,16,120),
            new("X","Top",50,0,16,120),new("Y","Top",50,16,16,120)],"hypothetical geometry only",true);
        var d=SafeAlternativeDefinition.Prepare(new(req,null,opt,layers));
        Assert.NotNull(d.ShearMeshStations);Assert.NotEmpty(d.ShearMeshStations!.X);
        var cuts=MultiRaftShear.Create(d.Mesh,layers).Cuts.Where(c=>c.GeometryEligible).ToArray();
        Assert.All(cuts,c=>Assert.Contains(d.Mesh.Nodes,n=>c.Axis=="X"?n.X==c.X0:n.Y==c.Y0));
        Assert.Equal(980,d.Loads.Cases[0].DownKn,8);Assert.Equal(-295,d.Loads.Cases[0].MxKnM,8);Assert.Equal(190,d.Loads.Cases[0].MyKnM,8);
        Assert.Equal(2,d.Loads.StiffZonePanels.Sum(p=>p.AreaM2),8);
        Assert.Throws<ArgumentException>(()=>M.Create(req,new([999],[])));
    }
    [Fact]
    public void MeshAlignedNodalRecoveryChecksExternalEquilibriumAndBoundarySoil()
    {
        var nodes=new[]{new NativeMeshAlignedCut.Node("a",0,0,0,0),new("b",1,0,0,0),new("c",2,0,40,10),
            new("d",0,1,0,0),new("e",1,1,0,0),new("f",2,1,40,10)};
        var cells=new[]{new NativeMeshAlignedCut.Cell("L",10,[new("a",0),new("b",5),new("e",5),new("d",0)]),
            new NativeMeshAlignedCut.Cell("R",10,[new("b",-5),new("c",10),new("f",10),new("e",-5)])};
        var cut=new MultiRaftShear.Cut("x","A","X","Plus","Bottom",500,1,0,1,1,1,true,"NOT_CHECKED","synthetic");
        var result=NativeMeshAlignedCut.Integrate(cut,nodes,cells,[]);
        Assert.Equal("MESH_ALIGNED_EQUILIBRIUM_WITHIN",result.Status);Assert.Equal(10,result.RecoveredKn!.Value,8);Assert.Equal(10,result.IndependentKn!.Value,8);
        Assert.Equal("NOT_CHECKED",NativeMeshAlignedCut.Integrate(cut with{X0=.9,X1=.9},nodes,cells,[]).Status);
        Assert.Equal("NOT_CHECKED",NativeMeshAlignedCut.Integrate(cut,nodes.Select(n=>n.Id=="c"?n with{ReactionZKn=11}:n).ToArray(),cells,[]).Status);
    }
    [Fact]
    public void PhysicalNativePartitionPreservesActualWallNodalRowsAndRejectsDuplicateSource()
    {
        var r=Request();var opts=new ColumnLoadPreview.Options(ColumnLoadPreview.LoadMethod.PointForceAndMoment,ColumnLoadPreview.StiffZone.None,[new("A","ManualReviewed",1,1,"synthetic"),new("B","ManualReviewed",1,1,"synthetic")],"synthetic point review");
        var regions=new FoundationDesigner.Core.Analysis.PhysicalRaftRegions.Request(new("BASE",new(-4,4,-3,3),0,.6,"M30",25,"synthetic"),[new("PAD",new(-2.6,-1.4,-.6,.6),0,.9,"M30",25,"synthetic thickening")],.4,1,true,"explicit included");
        var wgeom=new EtabsObservedWall.Geometry("W","WSEC","M30","P1",.3,[new("W1",-1,1,1),new("W2",-1,2,1)],[new("WT1",-1,1,4),new("WT2",-1,2,4)],"synthetic verified rectangle");
        ImportedEtabsReaction R(string j,string caseName,LoadCombinationType t,double p)=>new(new(j,j,caseName,"Single Value",0,0,0,p,0,0,0,true,true),new(caseName,EtabsResultKind.LinearAdditiveCombination,t),j,0,0,p,0,0,0);
        var rows=new[]{R("W1","serviceX",LoadCombinationType.Service,20),R("W2","serviceX",LoadCombinationType.Service,80),R("W1","strengthX",LoadCombinationType.Ultimate,30),R("W2","strengthX",LoadCombinationType.Ultimate,120)};
        var wall=new EtabsObservedWall.Source(r.Source.Catalog.ModelSha256,r.Source.Catalog.Model,wgeom,new(r.Source.Catalog.Model,DateTimeOffset.UnixEpoch,rows),"synthetic exclusive wall joint source");
        var manifest=new PhysicalNativeDefinition.Manifest(new(r,null,opts),regions,[],[wall]);var p=PhysicalNativeDefinition.Prepare(manifest);
        Assert.Equal(48,p.Physical.AreaM2,8);Assert.Equal(29.232,p.Physical.VolumeM3,8);Assert.Equal(14,p.Mesh.DesignStrips.Count);Assert.Equal(1080,p.Loads.Cases[0].DownKn,8);Assert.Equal(-475,p.Loads.Cases[0].MxKnM,8);Assert.Equal(90,p.Loads.Cases[0].MyKnM,8);
        var actual=p.Loads.Cases[0].PointLoads.Where(x=>x.IsWallTransfer).OrderBy(x=>x.Y).ToArray();Assert.Equal(2,actual.Length);Assert.Equal(-20,actual[0].FzKn);Assert.Equal(-80,actual[1].FzKn);Assert.All(actual,x=>Assert.Equal(0,x.PunchingDimensionX));
        var baselineX=p.Mesh.Nodes.Select(n=>n.X).Distinct().Order().ToArray();
        var refine=new PhysicalMeshRefinement.Request([],[],[new(baselineX[0],baselineX[1],(baselineX[1]-baselineX[0])/2)],[],.005,40);
        var refined=PhysicalNativeDefinition.Prepare(manifest with{LocalRefinement=refine});
        Assert.NotNull(refined.LocalRefinement);Assert.True(refined.Mesh.Panels.Count>p.Mesh.Panels.Count);
        Assert.Equal(p.Physical.VolumeM3,refined.Physical.VolumeM3,8);
        Assert.Equal(p.Loads.Cases[0].DownKn,refined.Loads.Cases[0].DownKn,8);
        Assert.Equal(p.Loads.Cases[0].MxKnM,refined.Loads.Cases[0].MxKnM,8);
        Assert.Equal(p.Loads.Cases[0].MyKnM,refined.Loads.Cases[0].MyKnM,8);
        Assert.Equal(p.Mesh.DesignStrips.Count,refined.Mesh.DesignStrips.Count);
        Assert.Equal(p.Loads.Cases[0].PointLoads.Select(a=>a with{NodeId=""}),refined.Loads.Cases[0].PointLoads.Select(a=>a with{NodeId=""}));
        Assert.Throws<ArgumentException>(()=>PhysicalNativeDefinition.Prepare(manifest with{LocalRefinement=refine with{ProtectedX=[baselineX[0]+.0001]}}));
        Assert.Throws<ArgumentException>(()=>PhysicalNativeDefinition.Prepare(manifest with{ObservedWalls=[wall,wall]}));
        var bad=rows.ToArray();bad[0]=bad[0] with{FzCompressionKn=99};Assert.Throws<ArgumentException>(()=>PhysicalNativeDefinition.Prepare(manifest with{ObservedWalls=[wall with{Reactions=wall.Reactions with{Reactions=bad}}]}));
        Assert.Throws<ArgumentException>(()=>PhysicalNativeDefinition.Prepare(manifest with{Geometry=regions with{SelfWeightAlreadyInSource=false}}));
    }
    [Fact]
    public void VariableDepthRebarPlansLocalActualElevationAndHoldsMissingDemandOrCoverage()
    {
        var r=Request();r=r with{Grades=r.Grades with{ReinforcementGrade="Fe415",FyMpa=415,FuMpa=500}};
        var opts=new ColumnLoadPreview.Options(ColumnLoadPreview.LoadMethod.PointForceAndMoment,ColumnLoadPreview.StiffZone.None,[new("A","ManualReviewed",1,1,"synthetic"),new("B","ManualReviewed",1,1,"synthetic")],"synthetic point review");
        var physical=new FoundationDesigner.Core.Analysis.PhysicalRaftRegions.Request(new("BASE",new(-4,4,-3,3),0,.6,"M30",25,"synthetic"),[new("PAD",new(-2.6,-1.4,-.6,.6),0,.9,"M30",25,"synthetic actual pad elevation")],.4,1,true,"explicit included");
        var m=new PhysicalNativeDefinition.Manifest(new(r,null,opts),physical,[]);string sha=new('C',64);var g=new VariableRaftRebarPlan.RegionSteel("PAD","M30","Fe415",415,.05,.05,.016,.016,.025,.2,"synthetic reviewed");
        var b=new VariableRaftRebarPlan.Band("P_X_BOT","PAD","MR_STRIP_A_003","X","Bottom",-2.6,-1.4,-.6,0,4,"synthetic actual band","synthetic continuation proof",true);
        var req=new VariableRaftRebarPlan.Request(m,sha,true,[g with{RegionId="BASE"},g],[b],[]);
        var automated=VariableRaftRebarPlan.Automatic(new(m,sha,true,req.Regions));Assert.NotNull(automated.Plan);Assert.All(automated.Plan!.Bands,bb=>Assert.StartsWith("NOT_CHECKED",bb.FlexuralStatus));Assert.All(automated.ReviewedGeometryRequest.Bands,bb=>Assert.False(bb.ActualProvidedGeometryVerified));Assert.Equal("NOT_CHECKED",automated.OverallDesign);
        var roster=FullRaftBandQualification.Evaluate(automated.ReviewedGeometryRequest,.05);
        Assert.True(roster.BandsWithEndHolds>0);
        Assert.Contains(roster.Bands,e=>e.Start=="NOT_CHECKED_THICKNESS_TRANSITION_AT_END"||e.End=="NOT_CHECKED_THICKNESS_TRANSITION_AT_END");
        Assert.Contains(roster.Bands,e=>e.Start=="NOT_CHECKED_EXTERIOR_END_SETBACK"||e.End=="NOT_CHECKED_EXTERIOR_END_SETBACK");
        Assert.All(roster.Coverage,c=>Assert.Equal("NOT_CHECKED_ACTUAL_REGION_FACE_DIRECTION_COVERAGE",c.ActualCoverageStatus));
        Assert.All(roster.DemandGates,d=>Assert.Equal("NOT_CHECKED",d.Status));
        var partial=FullRaftBandQualification.Evaluate(req,.05);
        Assert.Equal(8,partial.Coverage.Length);
        Assert.Equal(1,partial.PlannedBands);
        Assert.Equal(2,partial.PlannedEndHolds);
        Assert.Contains(partial.Coverage,c=>c.Bands==0&&c.UncoveredAreaM2>0&&c.ActualCoverageStatus.StartsWith("NOT_CHECKED"));
        var inset=FullRaftBandQualification.Evaluate(req with {Bands=[b with {AlongFromM=-2.5,AlongToM=-1.5}]},.05);
        Assert.Equal(0,inset.PlannedEndHolds);
        Assert.Equal("NOT_CHECKED",inset.OverallDesign);
        Assert.Throws<ArgumentOutOfRangeException>(()=>FullRaftBandQualification.Evaluate(req,double.NaN));
        var nativeRequest=new NativeRaftBandTables.Request(new(m,sha,true,req.Regions),"16",.016,.0002011000061,NativeRaftBandTables.Material,415);
        var native=NativeRaftBandTables.Prepare(nativeRequest);Assert.Equal(native.Geometry.Rows,native.Assignments.Rows);Assert.Equal("NOT_CHECKED",native.OverallDesign);
        NativeRaftBandTables.VerifyRows(native.Geometry,native.Geometry);NativeRaftBandTables.VerifyRows(native.Assignments,native.Assignments);
        var bad=(string[])native.Assignments.Cells.Clone();bad[2]="WRONG_STEEL";Assert.Throws<ArgumentException>(()=>NativeRaftBandTables.VerifyRows(native.Assignments,native.Assignments with{Cells=bad}));
        var badGeom=(string[])native.Geometry.Cells.Clone();badGeom[5]="0";Assert.Throws<ArgumentException>(()=>NativeRaftBandTables.VerifyRows(native.Geometry,native.Geometry with{Cells=badGeom}));
        Assert.Throws<ArgumentException>(()=>NativeRaftBandTables.Prepare(nativeRequest with{NativeFyMpa=500}));
        var p=VariableRaftRebarPlan.Prepare(req);Assert.Equal(.058,p.NativePreview[0].VertOffsetM,8);Assert.Equal(.842,p.NativePreview[0].EffectiveDepthM,8);Assert.Equal(.9,p.NativePreview[0].LocalThicknessM,8);Assert.Equal("NOT_CHECKED",p.OverallDesign);Assert.Contains(p.Coverage,x=>x.Status=="NOT_CHECKED_INCOMPLETE_REINFORCEMENT_COVERAGE");Assert.StartsWith("NOT_CHECKED",p.Bands[0].FlexuralStatus);
        var top=b with{Id="P_X_TOP",Face="Top"};var inner=new VariableRaftRebarPlan.Band("P_Y_TOP","PAD","MR_STRIP_B_002","Y","Top",-.6,.6,-2.6,-2,4,"synthetic band","",false);var plan2=VariableRaftRebarPlan.Prepare(req with{Bands=[b,top,inner]});Assert.Equal(.842,plan2.NativePreview[1].VertOffsetM,8);Assert.Equal(.826,plan2.NativePreview[2].VertOffsetM,8);Assert.Equal(.826,plan2.NativePreview[2].EffectiveDepthM,8);
        var d=new VariableRaftRebarPlan.Demand(b.Id,"MR_ULS_002","ULS","Concurrent Step 1",100,0,sha,-2,.6,true,true,true,true,"synthetic exact local resultant");var sl=d with{SafeCase="MR_SLS_001",LimitState="SLS",SignedMomentKnM=40};var reviewed=VariableRaftRebarPlan.Prepare(req with{Demands=[d,sl]});Assert.Equal("WITHIN_LOCAL_FLEXURE_SECTION_ONLY",reviewed.Bands[0].FlexuralStatus);Assert.Equal("MR_ULS_002",reviewed.Bands[0].GoverningUlsCase);Assert.Equal("MR_SLS_001",reviewed.Bands[0].GoverningSlsCase);Assert.StartsWith("NOT_CHECKED",reviewed.Bands[0].CrackStatus);Assert.Equal("NOT_CHECKED",reviewed.OverallDesign);
        Assert.Equal("REVISE_LOCAL_FLEXURE_SECTION",VariableRaftRebarPlan.Prepare(req with{Demands=[d with{SignedMomentKnM=400},sl]}).Bands[0].FlexuralStatus);
        Assert.StartsWith("NOT_CHECKED",VariableRaftRebarPlan.Prepare(req with{Demands=[d with{IndependentLocalEquilibriumVerified=false},sl]}).Bands[0].FlexuralStatus);
        Assert.StartsWith("NOT_CHECKED",VariableRaftRebarPlan.Prepare(req with{Demands=[d with{AbsoluteTwistKnM=1},sl]}).Bands[0].FlexuralStatus);
        Assert.Throws<ArgumentException>(()=>VariableRaftRebarPlan.Prepare(req with{Bands=[b with{AlongFromM=-3}]}));Assert.Throws<ArgumentException>(()=>VariableRaftRebarPlan.Prepare(req with{Bands=[b,b with{Id="duplicate"}]}));Assert.Throws<ArgumentException>(()=>VariableRaftRebarPlan.Prepare(req with{SolidNoOpeningsReviewed=false}));
    }
    [Fact]
    public void ReviewedOffsetTransfersSignedMomentAndKeepsGlobalEquilibrium()
    {
        var r=Request();var original=M.Create(r);
        var changed=r with{Footprints=[r.Footprints[0] with{ReferenceX=-1.8,ReferenceY=.1,ReviewedReferenceEvidence="Reviewed synthetic offset"},r.Footprints[1]]};
        var p=M.Create(changed);var t=p.Cases[0].SupportTransfers[0];
        Assert.Equal(-2,t.SourceX,8);Assert.Equal(0,t.SourceY,8);Assert.Equal(-1.8,t.ReferenceX!.Value,8);Assert.Equal(.1,t.ReferenceY!.Value,8);
        Assert.Equal(10,t.OriginalMxKnM!.Value,8);Assert.Equal(-20,t.OriginalMyKnM!.Value,8);Assert.Equal(30,t.MxKnM,8);Assert.Equal(-60,t.MyKnM,8);
        Assert.Equal(t.MxKnM,t.ActualMxKnM,8);Assert.Equal(t.MyKnM,t.ActualMyKnM,8);Assert.Equal(original.Cases[0].MxKnM,p.Cases[0].MxKnM,8);Assert.Equal(original.Cases[0].MyKnM,p.Cases[0].MyKnM,8);
        var options=new ColumnLoadPreview.Options(ColumnLoadPreview.LoadMethod.PointForceAndMoment,ColumnLoadPreview.StiffZone.None,[new("A","ManualReviewed",1,1,"Synthetic"),new("B","ManualReviewed",1,1,"Synthetic")],"Reviewed synthetic transfer");
        var alt=SafeAlternativeDefinition.Prepare(new(changed,null,options));var point=alt.Loads.Cases[0].PointLoads.Single(x=>x.Joint=="A");
        Assert.Equal(-1.8,point.X,8);Assert.Equal(.1,point.Y,8);Assert.Equal(-200,point.FzKn,8);Assert.Equal(30,point.MxKnM,8);Assert.Equal(-60,point.MyKnM,8);
        Assert.Equal(1,point.PunchingDimensionX,8);Assert.Equal(1,point.PunchingDimensionY,8);Assert.Empty(alt.Loads.StiffZonePanels);
        Assert.Throws<ArgumentException>(()=>M.Create(changed with{Footprints=[changed.Footprints[0] with{ReviewedReferenceEvidence=null},changed.Footprints[1]]}));
        Assert.Throws<ArgumentException>(()=>M.Create(changed with{Footprints=[changed.Footprints[0] with{ReferenceY=null},changed.Footprints[1]]}));
        Assert.Throws<ArgumentException>(()=>M.Create(changed with{Footprints=[changed.Footprints[0] with{ReferenceX=4.1},changed.Footprints[1]]}));
        var signed=Request(true);var signedShift=M.Create(signed with{Footprints=[changed.Footprints[0],signed.Footprints[1]]});
        Assert.Equal(M.Create(signed).Cases[0].MxKnM,signedShift.Cases[0].MxKnM,8);
        Assert.Equal(5,signedShift.Cases[0].SupportTransfers[0].MxKnM,8);
    }
    [Fact] public void ExplicitSixComponentReferenceShiftPreservesOriginMomentWithoutQualifyingLateralPath()
    {
        var t=ReviewedReferenceShift.Move(new(2,3,5),new(-1,1,1),new(4,-6,-10),new(11,12,13));
        Assert.Equal(new ReviewedReferenceShift.V(4,-6,-10),t.Force);
        Assert.Equal(new ReviewedReferenceShift.V(15,58,-13),t.TargetMoment); // (3,2,4) × (4,-6,-10) = (4,46,-26)
        Assert.Equal(new ReviewedReferenceShift.V(11,52,-11),t.OriginMoment); // (2,3,5) × force
        Assert.Throws<ArgumentException>(()=>ReviewedReferenceShift.Move(new(double.NaN,0,0),new(0,0,0),new(0,0,0),new(0,0,0)));
    }
    [Fact] public void PhysicalLocalColumnAndDropCriticalGeometrySeparateDepthsAndHoldUnsafeTransitions()
    {
        var r=Request();r=r with{Geometry=r.Geometry with{Thickness=.4}};
        var opts=new ColumnLoadPreview.Options(ColumnLoadPreview.LoadMethod.PointForceAndMoment,ColumnLoadPreview.StiffZone.None,[new("A","ManualReviewed",.4,.6,"Synthetic"),new("B","ManualReviewed",1,1,"Synthetic")],"Reviewed transfer");
        var g=new FoundationDesigner.Core.Analysis.PhysicalRaftRegions.Request(new("BASE",new(-4,4,-3,3),0,.4,"M30",25,"synthetic"),[new("DROP",new(-2.9,-1.1,-1,1),0,.6,"M30",25,"synthetic")],.4,1,true,"explicit included");
        var m=new PhysicalNativeDefinition.Manifest(new(r,null,opts),g,[]);
        var q=new PhysicalCriticalSections.Request(m,"A","DROP",true,true,[new("BASE","Top",.342,.342,"Reviewed synthetic layers"),new("BASE","Bottom",.342,.342,"Reviewed synthetic layers"),new("DROP","Top",.542,.542,"Reviewed synthetic layers"),new("DROP","Bottom",.542,.542,"Reviewed synthetic layers")],"Explicit candidate geometry basis");
        var p=PhysicalCriticalSections.Create(q);Assert.Equal(4,p.Perimeters.Count);Assert.Equal(16,p.Cuts.Count);Assert.Equal("NOT_CHECKED",p.OverallDesign);
        var inner=p.Perimeters.First(x=>x.Location=="ColumnFace");var outer=p.Perimeters.First(x=>x.Location=="DropEdge");
        Assert.Equal(4.168,inner.B0m,8);Assert.Equal(1.075764,inner.AreaM2,8);Assert.Equal(8.968,outer.B0m,8);Assert.Equal(5.016564,outer.AreaM2,8);
        Assert.All(p.Perimeters,x=>Assert.Equal("GEOMETRY_CANDIDATE_ONLY_NOT_CHECKED",x.Status));
        var small=g with{Pedestals=[g.Pedestals[0] with{Plan=new(-2.4,-1.6,-.45,.45)}]};
        var blocked=PhysicalCriticalSections.Create(q with{Model=m with{Geometry=small}});Assert.All(blocked.Perimeters.Where(x=>x.Location=="ColumnFace"),x=>Assert.StartsWith("NOT_CHECKED_REGION",x.Status));
        Assert.Throws<ArgumentException>(()=>PhysicalCriticalSections.Create(q with{SolidNoOpeningsReviewed=false}));
        Assert.Throws<ArgumentException>(()=>PhysicalCriticalSections.Create(q with{OuterDropPerimeterApplicableReviewed=false}));
    }
    [Fact]
    public void ExactTensorWitnessRetainsMandatoryPointsAndSpanCaps()
    {
        var baseReq=Request();
        var baseline=M.Create(baseReq);
        double[] x=baseline.Nodes.Select(n=>n.X).Distinct().Order().ToArray(),y=baseline.Nodes.Select(n=>n.Y).Distinct().Order().ToArray();
        var exact=M.Create(baseReq,new(x,y,true));
        Assert.Equal(baseline.Nodes,exact.Nodes);
        Assert.Equal(baseline.Panels.Count,exact.Panels.Count);
        Assert.Throws<ArgumentException>(()=>M.Create(baseReq,new(x.Where(v=>v!=baseReq.Geometry.CenterX).ToArray(),y,true)));
        Assert.Throws<ArgumentException>(()=>M.Create(baseReq,new(x.Skip(1).ToArray(),y,true)));
        Assert.Throws<ArgumentException>(()=>C2ContourMeshWitness.Prepare(baseline,new("ALIGNED_083")));
    }
}
