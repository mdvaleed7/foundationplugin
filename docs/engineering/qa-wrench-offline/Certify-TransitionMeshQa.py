"""Exact-rational, convex 3/4-node synthetic geometry certifier. No native IO."""
from fractions import Fraction as Q
from collections import Counter
from math import hypot
import unittest
def require(ok,msg):
    if not ok: raise ValueError(msg)
def sub(a,b): return (a[0]-b[0],a[1]-b[1])
def cross(a,b): return a[0]*b[1]-a[1]*b[0]
def orient(a,b,c): return cross(sub(b,a),sub(c,a))
def edges(p): return list(zip(p,p[1:]+p[:1]))
def area2(p): return sum(cross(a,b) for a,b in edges(p))
def moment(p):
    # Signed exact area, first moment of area about x/y coordinates.
    return (area2(p)/2,sum((a[0]+b[0])*cross(a,b) for a,b in edges(p))/6,
            sum((a[1]+b[1])*cross(a,b) for a,b in edges(p))/6)
def clip_convex(p,q):
    for a,b in edges(q):
        out=[]
        if not p: break
        for u,v in edges(p):
            h,k=orient(a,b,u),orient(a,b,v)
            if h>=0: out.append(u)
            if (h<0<k) or (k<0<h):
                t=h/(h-k);out.append((u[0]+t*(v[0]-u[0]),u[1]+t*(v[1]-u[1])))
        p=out
    return p
def rect(x0,y0,x1,y1): return [(Q(x0),Q(y0)),(Q(x1),Q(y0)),(Q(x1),Q(y1)),(Q(x0),Q(y1))]
def on(a,b,p):
    return orient(a,b,p)==0 and all(min(x,y)<=z<=max(x,y) for x,y,z in zip(a,b,p))
def edge_key(a,b): return tuple(sorted((a,b)))
def certificate(cells,domain,regions,protected,loads,min_length=Q(1,8),aspect=8,cap=4096):
    """cells=(region,vertices), regions=(convex rect, thickness, signed pressure).
    Explicit convex polygons only; exact rational coords; point loads=(xy,Fz,Mx,My).
    Synthetic scope limited to 256 cells to bound quadratic independent checks.
    Cap cannot exceed production 4096; lower diagnostic cap is not a relaxation.
    """
    require(0<len(cells)<=min(cap,256) and 0<cap<=4096,'cell cap')
    require(min_length>0 and 1<=aspect<=8,'quality limits')
    require(len(domain)==4 and all(orient(a,b,c)>0 for a,b,c in zip(domain,domain[1:]+domain[:1],domain[2:]+domain[:2])),'domain')
    for name,(p,t,pressure) in regions.items():
        require(t>0 and len(p)==4 and all(orient(a,b,c)>0 for a,b,c in zip(p,p[1:]+p[:1],p[2:]+p[:2])),'region')
        require(all(orient(a,b,v)>=0 for a,b in edges(domain) for v in p),'region outside domain')
    for i,(_, (p,_,_)) in enumerate(regions.items()):
        for _,(q,_,_) in list(regions.items())[i+1:]:
            z=clip_convex(p,q);require(not z or area2(z)==0,'region overlap')
    require(sum(moment(p)[0] for p,_,_ in regions.values())==moment(domain)[0],'region gap')
    tally=Counter();direction=Counter();vertices=set();polys=[];measure={}
    total=[Q(0)]*3; load=[Q(0)]*3; min_alt=float('inf'); max_aspect=0
    for tag,p in cells:
        require(tag in regions and len(p) in (3,4) and len(set(p))==len(p),'topology')
        require(all(isinstance(v,Q) for xy in p for v in xy),'exact coordinates')
        require(all(orient(a,b,c)>0 for a,b,c in zip(p,p[1:]+p[:1],p[2:]+p[:2])),'convex CCW polygon')
        r,thick,pressure=regions[tag]
        require(all(orient(a,b,v)>=0 for a,b in edges(r) for v in p),'cell crosses region')
        for a,b in edges(p):
            k=edge_key(a,b);tally[k]+=1;direction[k]+=1 if (a,b)==k else -1
        vertices.update(p);polys.append(p)
        lengths=[hypot(*sub(a,b)) for a,b in edges(p)]
        altitude=min(float(abs(orient(a,b,c)))/hypot(*sub(a,b))
                     for a,b in edges(p) for c in p if c not in (a,b))
        # Longest element edge / minimum perpendicular vertex distance; same rule for quad/triangle.
        ratio=max(lengths)/altitude
        require(min(min(lengths),altitude)>=float(min_length)-1e-12 and ratio<=aspect+1e-12,'aspect or altitude')
        min_alt=min(min_alt,altitude);max_aspect=max(max_aspect,ratio)
        ar,ix,iy=moment(p);measure[tag]=measure.get(tag,Q(0))+ar
        total[0]+=ar;total[1]+=ar*thick;total[2]+=ar*thick*25
        load[0]+=pressure*ar;load[1]+=pressure*iy;load[2]-=pressure*ix
    for i,p in enumerate(polys):
        for q in polys[i+1:]:
            z=clip_convex(p,q);require(not z or area2(z)==0,'positive overlap')
    for a,b in tally:
        require(not any(on(a,b,v) and v not in (a,b) for v in vertices),'hanging node')
        exterior=any(on(u,v,a) and on(u,v,b) for u,v in edges(domain))
        require(tally[a,b]==(1 if exterior else 2) and abs(direction[a,b])==(1 if exterior else 0),'edge ownership')
    for tag,(p,_,_) in regions.items():require(measure.get(tag,Q(0))==moment(p)[0],'region area gap')
    require(total[0]==moment(domain)[0],'domain area gap')
    for a,b in protected:
        require(a!=b and a in vertices and b in vertices,'missing protected endpoint')
        # exact interval partition, ordered along dominant direction, all atomic edges.
        j=0 if a[0]!=b[0] else 1
        chain=sorted((v for v in vertices if on(a,b,v)),key=lambda v:v[j])
        require(all(edge_key(u,v) in tally for u,v in zip(chain,chain[1:])),'protected segment gap')
    require(len({xy for xy,*_ in loads})==len(loads),'ambiguous load anchor')
    for xy,fz,mx,my in loads:
        require(xy in vertices,'missing point load anchor')
        load[0]+=fz;load[1]+=mx+xy[1]*fz;load[2]+=my-xy[0]*fz
    expected=[Q(0)]*3
    for p,t,q in regions.values():
        ar,ix,iy=moment(p);expected[0]+=ar*q;expected[1]+=iy*q;expected[2]-=ix*q
    for (x,y),fz,mx,my in loads:expected[0]+=fz;expected[1]+=mx+y*fz;expected[2]+=my-x*fz
    require(load==expected,'signed load parity')
    require(total[1]==sum(moment(p)[0]*t for p,t,_ in regions.values()),'volume parity')
    return {'status':'SYNTHETIC_GEOMETRY_ONLY','cells':len(cells),'areaVolumeWeight':total,
            'signedFzMxMy':load,'minAltitude':min_alt,'maxAspect':max_aspect}
def fixture():
    p=lambda x,y:(Q(x),Q(y))
    left=[p(0,0),p(1,0),p(1,'1/2'),p(1,1),p(0,1)];c=p('1/2','1/2')
    cells=[('A',[a,b,c]) for a,b in edges(left)]+[('B',rect(1,0,2,'1/2')),('B',rect(1,'1/2',2,1))]
    return cells,rect(0,0,2,1),{'A':(rect(0,0,1,1),Q('3/5'),Q(-10)),
      'B':(rect(1,0,2,1),Q('4/5'),Q(4))},[(p(1,0),p(1,1)),(p(0,0),p(2,0))],[(c,Q(-2),Q(3),Q(-1))]
class Tests(unittest.TestCase):
    def test_transition(self):
        a=certificate(*fixture());self.assertEqual(a['cells'],7)
        self.assertEqual(a['areaVolumeWeight'],[Q(2),Q('7/5'),Q(35)])
        self.assertEqual(a['signedFzMxMy'],[Q(-8),Q(-1),Q(-1)])
    def bad(self,args):
        with self.assertRaises(ValueError):certificate(*args)
    def test_hanging(self):
        c,d,r,p,l=fixture();self.bad(([('A',rect(0,0,1,1))]+c[-2:],d,r,p,[]))
    def test_equal_area_gap_overlap(self):
        c,d,r,p,l=fixture();self.bad((c[:-1]+[c[-2]],d,r,p,l))
    def test_missing_protected(self):
        c,d,r,p,l=fixture();self.bad((c,d,r,p+[((Q(0),Q(0)),(Q(2),Q(1)))],l))
    def test_reversed(self):
        c,d,r,p,l=fixture();c[0]=('A',list(reversed(c[0][1])));self.bad((c,d,r,p,l))
    def test_missing_load(self):
        c,d,r,p,l=fixture();self.bad((c,d,r,p,[((Q('1/3'),Q('1/3')),Q(1),Q(0),Q(0))]))
    def test_caps_and_quality(self):
        with self.assertRaises(ValueError):certificate(*fixture(),cap=6)
        with self.assertRaises(ValueError):certificate(*fixture(),min_length=Q('3/4'))
        with self.assertRaises(ValueError):certificate(*fixture(),aspect=1.9)
if __name__=='__main__':unittest.main()
