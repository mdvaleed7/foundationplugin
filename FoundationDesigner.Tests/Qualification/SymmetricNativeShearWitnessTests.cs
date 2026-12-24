using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using FoundationDesigner.Core.Analysis;

namespace FoundationDesigner.Tests.Qualification;

public sealed class SymmetricNativeShearWitnessTests
{
    [Fact] public void IndependentOracleAndScope()
    {
        var a=SymmetricNativeShearWitness.AnalyticalReference();
        Assert.Equal(23.898856867907625,a.CenterPressureKpa,8);
        Assert.Equal(20.415869049390963,a.EdgePressureKpa,8);
        Assert.Equal(-18.223852869446606,a.LocalShearKn,8);
        Assert.Equal(-36.44770573889321,a.FullShearKn,8);
        Assert.Equal("NOT_CHECKED",SymmetricNativeShearWitness.Design);
        Assert.Equal("SYMMETRIC_THIN_SHELL_WINKLER_SYNTHETIC_ONLY",SymmetricNativeShearWitness.Scope);
    }
    [Fact] public void ManufacturedRowsPassTwoMeshesWithoutDesignCredit()
    {
        using var c=new Fixture("coarse");using var f=new Fixture("fine");
        var result=SymmetricNativeShearWitness.ReplayPair(c.Archive,f.Archive);
        Assert.Equal("TWO_MESH_SYMMETRIC_DEMAND_WITHIN",result.Status);
        Assert.Equal("NOT_CHECKED",result.DesignStatus);
        Assert.Equal(612,result.Coarse.Panels);Assert.Equal(2244,result.Fine.Panels);
        Assert.Equal(-18.223852869446606,result.Fine.Finite.RightOnRightKn,8);
        Assert.Equal(18.223852869446606,result.Fine.Finite.LeftOnLeftKn,8);
        Assert.Equal(-36.44770573889321,result.Fine.Full.RightOnRightKn,8);
        Assert.True(result.Fine.Finite.MaxRelativeError<.001);
    }
    [Theory]
    [InlineData("force")]
    [InlineData("case")]
    [InlineData("mesh")]
    [InlineData("material")]
    [InlineData("duplicate")]
    [InlineData("hash")]
    public void CorruptOrUnsupportedEvidenceNeverAccepted(string fault)
    {
        using var c=new Fixture("coarse",fault);
        using var f=new Fixture("fine");
        Assert.Throws<ArgumentException>(()=>SymmetricNativeShearWitness.ReplayPair(c.Archive,f.Archive));
    }

    // Artificial arrays generated from a separate fixed analytical solution; not native solver evidence.
    private sealed class Fixture : IDisposable
    {
        private const double D=133333.33333333334,A=.4400558683966967;
        private readonly double[] coef=[.00007243650394975536,.00004496985333609012,.000622506339445626,.0005050999821597805];
        double F(double t,int n)=>new[]{1d,-1d}.SelectMany(s=>{
            var r=new Complex(s*A,A);var z=Complex.Pow(r,n)*Complex.Exp(r*t);return new[]{z.Real,z.Imaginary};}).Zip(coef,(a,b)=>a*b).Sum();
        double Q(double x)=>10+20000*F(Math.Abs(x-2),0);
        public SymmetricNativeShearWitness.Archive Archive {get;}
        private readonly string folder=Path.Combine(Path.GetTempPath(),"synthetic-shear-witness-"+Guid.NewGuid().ToString("N"));
        static string Sha(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        public Fixture(string mesh,string? fault=null)
        {
            Directory.CreateDirectory(folder);
            string fdb=Path.Combine(folder,"SYNTH_WINKLER_4X2_NOT_FOR_CONSTRUCTION.FDB");File.WriteAllText(fdb,"unit test manufactured evidence "+mesh);
            string sha=Sha(fdb),rawPath=Path.Combine(folder,"native-joint-forces.json"),planPath=Path.Combine(folder,"fixture-plan-readback.json");
            double h=mesh=="coarse"?.125:.0625,delta=h/2,cut=2.492,mirror=4-cut;
            double[] mandatory=[0,mirror-delta,mirror,mirror+delta,2,cut-delta,cut,cut+delta,4];
            var x=new List<double>{0};for(int j=0;j<mandatory.Length-1;j++){double l=mandatory[j],r=mandatory[j+1];int n=(int)Math.Ceiling((r-l)/h-1e-9);for(int i=1;i<=n;i++)x.Add(i==n?r:l+(r-l)*i/n);}
            var y=new List<double>{0};for(int j=0;j<(int)(2/h);j++)y.Add((j+.5)*h);y.Add(2);
            double Tributary(List<double> a,int i)=>(i==0?0:(a[i]-a[i-1])/2)+(i==a.Count-1?0:(a[i+1]-a[i])/2);
            string Node(int i,int j)=>$"n{i}_{j}";
            var coords=new Dictionary<string,double[]>();var conn=new Dictionary<string,string[]>();
            var reaction=new List<(string E,string P,double Z)>();var displacement=new List<(string E,string P,double Z)>();var area=new List<(string E,string P,double Z)>();
            for(int i=0;i<x.Count;i++)for(int j=0;j<y.Count;j++){
                string n=Node(i,j);coords.Add(n,new[]{x[i],y[j],0d});
                reaction.Add((n,"",Q(x[i])*Tributary(x,i)*Tributary(y,j)));
                displacement.Add((n,"",-Q(x[i])/20000));
            }
            for(int i=0;i<x.Count-1;i++)for(int j=0;j<y.Count-1;j++){
                string el=$"e{i}_{j}";var corners=new[]{(i,j),(i+1,j),(i+1,j+1),(i,j+1)};
                conn.Add(el,corners.Select(t=>Node(t.Item1,t.Item2)).ToArray());
                foreach(var (ix,iy) in corners){
                    double xx=x[ix],sign=xx==2?(x[i]>=2?1:-1):(xx>2?1:-1);
                    double T=sign*(-D*F(Math.Abs(xx-2),3));
                    double edge=(ix==i?T:-T)*(y[j+1]-y[j])/2;
                    double rShare=Q(xx)*(x[i+1]-x[i])*(y[j+1]-y[j])/4;
                    area.Add((el,Node(ix,iy),edge+rShare));
                }
            }
            if(fault=="force"){var v=area[0];area[0]=(v.E,v.P,v.Z+5);}
            if(fault=="mesh")coords.Remove(coords.Keys.First());
            if(fault=="duplicate")area.Add(area[0]);
            object Rows(List<(string E,string P,double Z)> values,bool isArea)=>new
            {
                n=values.Count,obj=values.Select(a=>a.E),elm=values.Select(a=>a.E),point=isArea?values.Select(a=>a.P).ToArray():Array.Empty<string>(),
                lc=Enumerable.Repeat(fault=="case"?"WRONG":"QA_WK_NONLINEAR",values.Count),stepType=Enumerable.Repeat("Step",values.Count),stepNum=Enumerable.Repeat(1d,values.Count),
                f1=new double[values.Count],f2=new double[values.Count],f3=values.Select(a=>a.Z),m1=new double[values.Count],m2=new double[values.Count],m3=new double[values.Count]
            };
            File.WriteAllText(planPath,JsonSerializer.Serialize(new{mesh,maxPanelSizeM=h,nodes=x.Count*y.Count,panels=(x.Count-1)*(y.Count-1),x,y,cutX=cut,localY=new[]{.5,1.5},
                materialE_kPa=fault=="material"?24e6:25e6,poisson=0d,slabThicknessM=.4,soilK_kNm3=20000d,uniformDown_kPa=10d,centralLineDown_kN=100d,expectedTotalDown_kN=180d,
                native=new{path=fdb,@case="QA_WK_NONLINEAR"}}));
            File.WriteAllText(rawPath,JsonSerializer.Serialize(new{path=fdb,sha,@case="QA_WK_NONLINEAR",unit="kN_m_C",finished=true,selectionRestored=true,coords,connectivity=conn,area=Rows(area,true),react=Rows(reaction,false),displacement=Rows(displacement,false)}));
            Archive=new(folder,Sha(planPath),fault=="hash"?new string('0',64):Sha(rawPath),sha);
        }
        public void Dispose()
        {
            // Test-owned exact uniquely named temp path only.
            var f=Path.GetFullPath(folder);var tmp=Path.GetFullPath(Path.GetTempPath());if(!f.StartsWith(tmp,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(f).StartsWith("synthetic-shear-witness-",StringComparison.Ordinal))throw new InvalidOperationException("Wrong fixture cleanup");
            if(Directory.Exists(f))Directory.Delete(f,true);
        }
    }
}
