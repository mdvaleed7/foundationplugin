using System.Numerics;
using FoundationDesigner.Core.Analysis;
using Xunit.Abstractions;

namespace FoundationDesigner.Tests.Qualification;

public sealed class RaftStripReductionTests(ITestOutputHelper output)
{
    [Fact]
    public void NonManufacturedStepPressureMatchesIndependentFreeEndStrip()
    {
        // At nu=0, a unidirectional w(x) has M_y=M_xy=0 and the long plate edges are naturally free.
        const double L=6,B=4,E=25e6,T=.2,K=20000,Left=40,Right=50;
        var r=FreeEdgeRaft.Solve(new(L,B,T,E,0,K,new[]{new FreeEdgeRaft.Patch(-3,0,-2,2,Left),
            new FreeEdgeRaft.Patch(0,3,-2,2,Right)}));
        double d=E*Math.Pow(T,3)/12;
        double beta=Math.Pow(K/(4*d),.25);
        Complex a=new(beta,beta), b=new(-beta,beta);
        double Basis(int term,int derivative,double x)
        {
            var z=term<2?a:b;
            var v=Complex.Pow(z,derivative)*Complex.Exp(z*x);
            return term%2==0?v.Real:v.Imaginary;
        }
        // Independent exact homogeneous solutions plus piecewise q/k particular deflection.
        // Left/right free moment and shear, plus matching w,w',w'',w''' at step.
        var system=new double[8,9];
        for(int j=0;j<4;j++)
        {
            system[0,j]=Basis(j,2,-L/2); system[1,j]=Basis(j,3,-L/2);
            system[2,4+j]=Basis(j,2,L/2); system[3,4+j]=Basis(j,3,L/2);
            for(int m=0;m<4;m++) { system[4+m,j]=Basis(j,m,0); system[4+m,4+j]=-Basis(j,m,0); }
        }
        system[4,8]=(Right-Left)/K;
        for(int row=0;row<8;row++)
        {
            double scale=Enumerable.Range(0,8).Max(j=>Math.Abs(system[row,j]));
            for(int j=0;j<9;j++) system[row,j]/=scale;
        }
        for(int i=0;i<8;i++)
        {
            int pivot=Enumerable.Range(i,8-i).MaxBy(row=>Math.Abs(system[row,i]));
            Assert.True(Math.Abs(system[pivot,i])>1e-12);
            for(int j=i;j<9;j++) (system[i,j],system[pivot,j])=(system[pivot,j],system[i,j]);
            double v=system[i,i];
            for(int j=i;j<9;j++) system[i,j]/=v;
            for(int j=0;j<8;j++)
            {
                if(j==i) continue;
                double c=system[j,i];
                for(int k=i;k<9;k++) system[j,k]-=c*system[i,k];
            }
        }
        double Exact(double x,int derivative)
        {
            int start=x<0?0:4;
            double particular=derivative==0?(x<0?Left:Right)/K:0;
            return particular+Enumerable.Range(0,4).Sum(j=>system[start+j,8]*Basis(j,derivative,x));
        }
        var wm=r.Samples.Max(s=>Math.Abs(s.DownM-Exact(s.X,0))) /
            r.Samples.Max(s=>Math.Abs(Exact(s.X,0)));
        var mm=r.Samples.Max(s=>Math.Abs(s.MxKnMPerM+d*Exact(s.X,2))) /
            r.Samples.Max(s=>Math.Abs(d*Exact(s.X,2)));
        output.WriteLine($"Exact free-ended strip: max relative field discrepancy w={wm:P6}, Mx={mm:P6}; p delta={r.OrderRelativeDifference:P6}; soil={r.SoilKn:G10}; xR={r.SoilCentreXM:G10}");
        Assert.InRange(wm,0,.001);
        Assert.InRange(mm,0,.025);
        Assert.All(r.Samples,s=>Assert.InRange(Math.Abs(s.MyKnMPerM)+Math.Abs(s.MxyKnMPerM),0,1e-6));
        Assert.InRange(Math.Abs(r.SoilKn-1080),0,1e-7);
        Assert.InRange(Math.Abs(r.SoilCentreXM-1.0/6),0,1e-8);
        // Section at x=1, toward positive free edge. Integrate plate bending and independent exact beam force.
        const double cut=1;
        double exactMoment=-B*d*Exact(cut,2);
        double exactCutForce=-B*d*Exact(cut,3); // free end shear is zero
        var moment=RaftDemands.IntegrateStripMoment(r,RaftDemands.Axis.X,cut,-B/2,B/2);
        var shear=RaftDemands.IntegrateFullWidthCut(r,RaftDemands.Axis.X,cut,RaftDemands.FreeSide.Positive);
        var opposite=RaftDemands.IntegrateFullWidthCut(r,RaftDemands.Axis.X,cut,RaftDemands.FreeSide.Negative);
        Assert.InRange(Math.Abs(moment.SignedKnM-exactMoment),0,.025*Math.Abs(exactMoment));
        Assert.InRange(Math.Abs(moment.PositiveKnM-moment.SignedKnM),0,1e-7);
        Assert.InRange(Math.Abs(moment.NegativeKnM)+Math.Abs(moment.SignedTwistKnM),0,1e-7);
        Assert.InRange(Math.Abs(shear.NetDownKn-exactCutForce),0,.005);
        Assert.InRange(Math.Abs(opposite.NetDownKn+shear.NetDownKn),0,1e-7);
        // An explicitly designated interior vertical control rectangle. Exact strip derivative integration.
        double a0=.25,a1=1.25;
        double exactArea=d*(Exact(a1,3)-Exact(a0,3));
        var area=RaftDemands.IntegrateInteriorControlArea(r,new(a0,a1,-.5,.5));
        Assert.InRange(Math.Abs(area.NetDownKn-exactArea),0,.005);
        Assert.Throws<ArgumentException>(()=>RaftDemands.IntegrateInteriorControlArea(r,new(-3,1,-.5,.5)));
        output.WriteLine($"Independent section demands: Mx={moment.SignedKnM:G10}/{exactMoment:G10} kNm; full-width cut net down={shear.NetDownKn:G10}/{exactCutForce:G10} kN; interior net down={area.NetDownKn:G10}/{exactArea:G10} kN.");
    }
}
