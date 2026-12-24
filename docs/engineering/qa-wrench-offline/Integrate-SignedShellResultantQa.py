"""Private diagnostic only: integrate explicit shell-resultant edge traces.
CSI N/F and V refer to shell faces; M is stress moment with positive tension
at local bottom, so physical couple for an outward face n is -e3 x (M n).
Native reference location must be witnessed separately; no inferred offset.
"""
from dataclasses import dataclass
from math import sqrt,isfinite
import unittest

def dot(a,b): return sum(x*y for x,y in zip(a,b))
def add(a,b): return tuple(x+y for x,y in zip(a,b))
def sub(a,b): return tuple(x-y for x,y in zip(a,b))
def scale(a,s): return tuple(x*s for x in a)
def cross(a,b): return (a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0])
def norm(a): return sqrt(dot(a,a))
def need(ok,msg):
    if not ok: raise ValueError(msg)
def finite(v,n):
    need(len(v)==n and all(isfinite(x) for x in v),"Malformed finite vector")
def ordered_basis(b):
    need(len(b)==3,"Three local axes required")
    for e in b: finite(e,3)
    need(all(abs(dot(a,c)-(i==j))<1e-8 for i,a in enumerate(b) for j,c in enumerate(b)),"Nonorthonormal local axes")
    need(norm(sub(cross(b[0],b[1]),b[2]))<1e-8,"Not a right handed local basis")
def traction(row,b,n):
    finite(row,8);ordered_basis(b);finite(n,3)
    a,c,z=b
    need(abs(norm(n)-1)<1e-8 and abs(dot(z,n))<1e-8,"Cut outward normal must be unit in-plane")
    u,v=dot(n,a),dot(n,c)
    f11,f22,f12,m11,m22,m12,v13,v23=row
    F=add(add(scale(a,f11*u+f12*v),scale(c,f12*u+f22*v)),scale(z,v13*u+v23*v))
    M=scale(cross(z,add(scale(a,m11*u+m12*v),scale(c,m12*u+m22*v))),-1)
    return F,M

@dataclass(frozen=True)
class Edge:
    element:str
    node_a:str
    node_b:str
    a:tuple
    b:tuple
    basis:tuple
    row_a:tuple
    row_b:tuple
    offset:float  # explicit verified local-3 shift from node geometry to resultant origin

def clip_source_edge(e,start,end):
    """Interpolate only within a verified source element edge; no extrapolation."""
    for v in (start,end,e.a,e.b): finite(v,3)
    L=norm(sub(end,start));need(L>1e-8,"Degenerate band")
    t=scale(sub(end,start),1/L)
    sa,sb=(dot(sub(v,start),t) for v in (e.a,e.b))
    need(abs(sa-sb)>1e-8 and max(norm(sub(sub(v,start),scale(t,s))) for v,s in ((e.a,sa),(e.b,sb)))<1e-8,"Not an exact source cut edge")
    lo,hi=max(0.,min(sa,sb)),min(L,max(sa,sb))
    if hi-lo<=1e-8:return None
    finite(e.row_a,8);finite(e.row_b,8)
    def sample(s):
        f=(s-sa)/(sb-sa)
        need(-1e-8<=f<=1+1e-8,"Extrapolation forbidden")
        return (add(e.a,scale(sub(e.b,e.a),f)),add(e.row_a,scale(sub(e.row_b,e.row_a),f)),e.node_a if abs(f)<1e-8 else e.node_b if abs(f-1)<1e-8 else f"{e.node_a}:{e.node_b}@{f:.17g}")
    a,ra,na=sample(lo);b,rb,nb=sample(hi)
    return Edge(e.element,na,nb,a,b,e.basis,ra,rb,e.offset)

def integrate(edges,start,end,n,datum):
    for v in (start,end,n,datum):finite(v,3)
    span=sub(end,start);L=norm(span);need(L>1e-8,"Degenerate cut")
    t=scale(span,1/L);need(abs(dot(t,n))<1e-8,"Cut normal not perpendicular to edge")
    intervals=[];seen=set();Ftot=(0.,0.,0.);Mtot=(0.,0.,0.)
    for e in edges:
        need(e.element and e.node_a and e.node_b and e.node_a!=e.node_b and isfinite(e.offset),"Incomplete source identity/reference")
        key=(e.element,tuple(sorted((e.node_a,e.node_b))))
        need(key not in seen,"Duplicate element edge");seen.add(key)
        for v in (e.a,e.b): finite(v,3)
        ordered_basis(e.basis)
        d0,d1=(sub(v,start) for v in (e.a,e.b))
        s0,s1=dot(d0,t),dot(d1,t)
        need(max(norm(sub(d0,scale(t,s0))),norm(sub(d1,scale(t,s1))))<1e-8,"Edge not on exact cut")
        lo,hi=sorted((s0,s1));need(lo>=-1e-8 and hi<=L+1e-8 and hi-lo>1e-8,"Edge outside cut/degenerate")
        intervals.append((lo,hi));w=(hi-lo)/2
        f0,m0=traction(e.row_a,e.basis,n);f1,m1=traction(e.row_b,e.basis,n)
        # Along-edge linear resultants and positions: two-point Gauss exactly integrates r x F.
        for xi in (-1/sqrt(3),1/sqrt(3)):
            s=(1+xi)/2
            f=add(scale(f0,1-s),scale(f1,s));m=add(scale(m0,1-s),scale(m1,s))
            pos=add(add(scale(e.a,1-s),scale(e.b,s)),scale(e.basis[2],e.offset))
            Ftot=add(Ftot,scale(f,w));Mtot=add(Mtot,scale(add(m,cross(sub(pos,datum),f)),w))
    need(len(intervals)>0,"Missing cut edges")
    cursor=0.
    for a,b in sorted(intervals):
        need(abs(a-cursor)<1e-8,"Gap or overlap in edge trace");cursor=b
    need(abs(cursor-L)<1e-8,"Incomplete edge coverage")
    finite(Ftot+Mtot,6)
    return Ftot+Mtot


def compare_signed_witness(left,right,expected_right):
    """Check both independent expected vectors AND opposite closure, no false pass."""
    for v in (left,right,expected_right): finite(v,6)
    def ok(delta,target):
        return all(abs(a)<=max(.01,.01*abs(b)) for a,b in zip(delta,target))
    exp_l=scale(expected_right,-1)
    dl=sub(left,exp_l);dr=sub(right,expected_right);dc=add(left,right)
    return {"status":"WITHIN_OFFLINE_SCOPE_ONLY" if ok(dl,exp_l) and ok(dr,expected_right) and ok(dc,expected_right) else "HOLD_INDEPENDENT_ORACLE_OR_CLOSURE",
            "leftError":dl,"rightError":dr,"oppositeResidual":dc,"designStatus":"NOT_CHECKED"}

B=((1.,0.,0.),(0.,1.,0.),(0.,0.,1.))
N=(1.,0.,0.);O=(0.,0.,0.)
def edge(a,b,row1,row2=None,offset=0.,basis=B,tag="e"):
    return Edge(tag,tag+"a",tag+"b",a,b,basis,row1,row1 if row2 is None else row2,offset)
class Witness(unittest.TestCase):
    def almost(self,a,b):
        for x,y in zip(a,b): self.assertAlmostEqual(x,y,places=9)
    def test_opposite_closure_cannot_hide_half_torque(self):
        right=(0,0,40,-6.030663,-100.003331,0)
        left=tuple(-x for x in right)
        expected=(0,0,40,-12,-100,0)
        result=compare_signed_witness(left,right,expected)
        self.assertEqual(result["status"],"HOLD_INDEPENDENT_ORACLE_OR_CLOSURE")
        self.assertEqual(result["oppositeResidual"],(0,)*6)
        self.assertEqual(result["designStatus"],"NOT_CHECKED")
        self.assertEqual(compare_signed_witness(tuple(-x for x in expected),expected,expected)["status"],"WITHIN_OFFLINE_SCOPE_ONLY")
    def test_axial_offset(self):
        row=(50,0,0,0,0,0,0,0)
        a=(0,-1,0);b=(0,1,0)
        self.almost(integrate([edge(a,b,row,offset=.3)],a,b,N,O),(100,0,0,0,30,0))
        self.almost(integrate([edge(a,b,row,offset=.3)],a,b,N,(0,0,.3)),(100,0,0,0,0,0))
    def test_bending_twist_shear(self):
        row=(0,0,0,25,0,-6,20,0);a=(0,-1,0);b=(0,1,0)
        self.almost(integrate([edge(a,b,row)],a,b,N,O),(0,0,40,-12,-50,0))
        self.almost(integrate([edge(a,b,row)],a,b,(-1,0,0),O),(0,0,-40,12,50,0))
    def test_rotated_axes(self):
        # physical Nxx=50, Mxx=25, Vx=20; +90 local axes e1=Y,e2=-X.
        row=(0,50,0,0,25,0,0,-20);a=(0,-1,0);b=(0,1,0)
        self.almost(integrate([edge(a,b,row,basis=((0,1,0),(-1,0,0),(0,0,1)))],a,b,N,O),(100,0,40,0,-50,0))
    def test_linear_traction_moment_exact(self):
        a=(0,0,0);b=(0,2,0);m=(0,1,0)
        r0=(0,0,0,0,0,0,0,0);r1=(5,0,0,0,0,0,3,0);r2=(10,0,0,0,0,0,6,0)
        expected=(10,0,6,8,0,-40/3)
        self.almost(integrate([edge(a,b,r0,r2)],a,b,N,O),expected)
        self.almost(integrate([edge(m,b,r1,r2,tag="b"),edge(m,a,r1,r0,tag="a")],a,b,N,O),expected)
    def test_exact_intersected_endpoint_clipping(self):
        # Source -1.5 .. +1.5, desired -1 .. +1. F11=2+y; exact F=4, Mz=-2/3.
        a=(0,-1,0);b=(0,1,0);r0=(.5,0,0,0,0,0,0,0);r1=(3.5,0,0,0,0,0,0,0)
        src=edge((0,-1.5,0),(0,1.5,0),r0,r1)
        self.almost(integrate([clip_source_edge(src,a,b)],a,b,N,O),(4,0,0,0,0,-2/3))
        self.assertIsNone(clip_source_edge(edge((0,2,0),(0,3,0),r0,r1),a,b))
    def test_translation(self):
        a=(2,-1,0);b=(2,1,0);r=(50,0,0,25,0,-6,20,0)
        w=integrate([edge(a,b,r,offset=.3)],a,b,N,O)
        ref=(2,.1,.3)
        self.almost(integrate([edge(a,b,r,offset=.3)],a,b,N,ref),w[:3]+sub(w[3:],cross(ref,w[:3])))
    def test_reject_gap_overlap_bad_basis(self):
        a=(0,0,0);b=(0,2,0);m=(0,1,0);r=(1,)*8
        with self.assertRaises(ValueError):integrate([edge(a,m,r)],a,b,N,O)
        with self.assertRaises(ValueError):integrate([edge(a,b,r),edge(a,m,r,tag="b")],a,b,N,O)
        with self.assertRaises(ValueError):integrate([edge(a,b,r,basis=((1,0,0),(0,1,0),(0,0,-1)))],a,b,N,O)
        with self.assertRaises(ValueError):integrate([edge(a,b,r,offset=float("nan"))],a,b,N,O)
    def test_discontinuous_endpoint_not_averaged(self):
        a=(0,0,0);m=(0,1,0);b=(0,2,0)
        left=(0,0,0,10,0,0,0,0);right=(0,0,0,40,0,0,0,0)
        self.almost(integrate([edge(a,m,left,tag="a"),edge(m,b,right,tag="b")],a,b,N,O),(0,0,0,0,-50,0))
if __name__=="__main__": unittest.main()
