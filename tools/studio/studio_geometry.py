"""Original classroom geometry. Coordinates follow the Unity study in metres."""
from dataclasses import dataclass
import math
import random
import numpy as np

X, Y, Z = np.eye(3)
pi, sin, cos = math.pi, math.sin, math.cos
rng = random.Random(3261)


def unit(v):
    return np.array(v) / max(np.linalg.norm(v), 1e-9)


@dataclass(frozen=True)
class Surface:
    color: str
    # 0 solid, 1 oak, 2 floor, 3 felt, 4 luminous, 5 plaster
    kind: int = 0


def material(c):
    return c if isinstance(c, Surface) else Surface(c)


class Face:
    def __init__(self, points, shade, mapped, uv=None, normals=None):
        self.points = np.array(points)
        a, b = self.points[1] - self.points[0], self.points[-1] - self.points[0]
        n = unit(np.cross(a, b))
        self.normal = n
        self.normals = np.array(normals if normals is not None else [n] * len(points))
        self.shade = material(shade)
        self.mapped = mapped and self.shade.kind != 4
        self.width = np.linalg.norm(a)
        self.height = np.linalg.norm(b)
        self.packed = None
        self.board = False
        u, v = unit(a), unit(b)
        if self.shade.kind == 2:
            self.uv = self.points[:, [0, 2]] / [3.5, 3.5]
        elif self.shade.kind == 1:
            # Use long-grain wood on rails. Do not repeat the same strip on every slat.
            if self.width > self.height:
                u, v = v, u
            self.uv = self.points @ np.array([u / 1.24, v / 2.6]).T + [rng.random(), rng.random()]
        elif uv is not None:
            self.uv = np.asarray(uv)
        else:
            self.uv = self.points @ np.array([u, v]).T


faces = []
lights = []
oak = Surface('c99e76', 1)
walnut = Surface('956445', 1)
ash = Surface('d9b48e', 1)
slat = Surface('b28460', 1)
wall = Surface('d8dbd5', 5)
ivory = Surface('e8ece7', 5)
floor = Surface('c6ae98', 2)
rug = Surface('53666a', 3)
felt = Surface('435c60', 3)
fabric = Surface('75908c', 3)
dark = '263134'
brass = 'bd9456'
trim = '3d4645'
black = '192122'
lamp = Surface('fff1d1', 4)


def panel(c, a, b, color, mapped=True):
    c, a, b = np.asarray(c), .5 * np.array(a), .5 * np.array(b)
    faces.append(Face([c - a - b, c + a - b, c + a + b, c - a + b], color, mapped))


def box(c, dims, color, rot=0, mapped=None, basis=None):
    """Triads must be right handed. Flush joins have their own islands."""
    x, y, z = (X*cos(rot) - Z*sin(rot), Y, X*sin(rot) + Z*cos(rot)) if basis is None else basis
    vectors = [x * dims[0], y * dims[1], z * dims[2]]
    for i, v in enumerate(vectors):
        u, w = vectors[(i + 1) % 3], vectors[(i + 2) % 3]
        use_map = min(np.linalg.norm(u), np.linalg.norm(w)) > .054 if mapped is None else mapped
        for sign in (-1, 1):
            panel(c + v * (sign * .5), sign * u, w, color, use_map)


def cylinder(bottom, top, radius, color, r2=None, n=16, caps=True):
    bottom, top = np.array(bottom), np.array(top)
    axis = unit(top - bottom)
    u = unit(np.cross(axis, X if abs(axis[0]) < .8 else Z))
    v = np.cross(axis, u)
    r2 = radius if r2 is None else r2
    for i in range(n):
        a, b = 2*pi*i/n, 2*pi*(i+1)/n
        p, q = u*cos(a)+v*sin(a), u*cos(b)+v*sin(b)
        normal1, normal2 = (unit(k+axis*(radius-r2)/np.linalg.norm(top-bottom)) for k in (p,q))
        faces.append(Face([bottom+p*radius, bottom+q*radius, top+q*r2, top+p*r2],
                          color, False, normals=[normal1,normal2,normal2,normal1]))
        if caps:
            faces.append(Face([top,top+p*r2,top+q*r2], color, False))
            faces.append(Face([bottom,bottom+q*radius,bottom+p*radius], color, False))


def beam(a,b,w,h,color):
    a,b = np.array(a),np.array(b)
    t = unit(b-a)
    u = unit(np.cross(t,Z if abs(t[2]) < .96 else X))
    box((a+b)*.5, (w,h,np.linalg.norm(a-b)), color, basis=(u,np.cross(t,u),t))


def area(c, target, width, height, power, color):
    lights.append((c, target, width, height, power, color))


def walls():
    # 8.4 x 8.7 metre seminar room. Window opening on the west elevation.
    panel((0,0,.70), 8.4*Z, 8.4*X, floor)
    panel((0,3.48,.70), 8.4*X, 8.4*Z, ivory)
    for d in (-1,1):
        z=.7+d*4.2
        panel((0,1.74,z),-d*8.4*X,3.48*Y,wall)
        box((0,.06,z-d*.019),(8.38,.12,.035),walnut)
        box((0,3.32,z-d*.10),(8.38,.31,.19),oak)
        box((0,3.16,z-d*.098),(8.37,.027,.074),lamp)
        area((0,3.03,z-d*.18),(0,2.2,z),7.7,.11,38,'ffe1ab')
    panel((4.2,1.74,.70),8.4*Z,3.48*Y,wall)
    box((4.17,.06,.7),(.052,.12,8.39),walnut)
    box((-4.2,.29,.70),(.22,.58,8.4),wall)
    box((-4.2,3.275,.70),(.22,.41,8.4),wall)
    for z in [-3.17,4.57]:
        box((-4.2,1.83,z),(.24,2.5,.66),wall)
    for y in [.605,3.04]:
        box((-4.135,y,.70),(.14,.078,7.15),dark)
    box((-4.047,.55,.7),(.36,.075,7.16),oak)
    for i in range(8):
        box((-4.14,1.82,-2.8+i),(.125,2.45,.048),trim,mapped=False)
    box((-4.14,2.57,.7),(.10,.043,7.05),trim)
    # Substantial timber reveals and three wide piers around the glazing.
    for z in (-2.81,.19,2.19,4.21):
        box((-4.03,1.82,z),(.17,2.52,.125),oak)
    for z in [-1.31,1.19,3.19]:
        w=2.82 if z<0 else 1.81
        box((-3.976,2.99,z),(.081,.115,w),ivory)
        for i in range(4):
            box((-3.98,2.923-i*.051,z),(.101,.011,w),ash,mapped=False)
    # Exterior parapet and handrail keep the floor line visible in stereo.
    box((-4.85,.264,.7),(1.2,.12,7.6),'aca9a1')
    for z in np.arange(-3,4.6,1.25):
        cylinder((-5.33,.32,z),(-5.33,1.01,z),.018,trim,n=8)
    cylinder((-5.33,1.01,-3.0),(-5.33,1.01,4.38),.025,trim,n=12)
    area((-4.04,1.87,.75),(-.5,1.12,1.15),6.85,2.25,275,'dfefff')
    # Suspended acoustic rafts, dark shadow gaps, recessed luminaires.
    for i in range(7):
        x=(i-3)*1.135
        box((x,3.435,.7),(1.108,.085,7.72),Surface('e1ddd2',3),mapped=True)
        if i in (1,3,5):
            for z in (-1.05,2.48):
                for sign in (-1,1):
                    cylinder((x,3.155,z+sign*1.14),(x,3.395,z+sign*1.14),.0045,trim,n=6)
                box((x,3.137,z),(.105,.066,2.72),trim)
                box((x,3.103,z),(.083,.010,2.65),lamp)
                area((x,3.082,z),(x,0,z),.108,2.63,42,'fff2da')
    for x in (-3.87,3.87):
        box((x,3.294,.7),(.29,.355,8.39),oak)
        box((x,3.112,.7),(.055,.014,7.76),lamp)
    # The floor insert and its double woven border lead towards the lectern.
    box((-.12,.003,.83),(3.84,.006,4.25),rug)
    for i in [-1,1]:
        for inset,width in [(.062,.018),(.099,.005)]:
            box((-.12+i*(1.92-inset),.0069,.83),(width,.001,4.25-2*inset),'b7ae96',mapped=False)
            box((-.12,.0069,.83+i*(2.125-inset)),(3.84-2*inset,.001,width),'b7ae96',mapped=False)


def elevation():
    # Continuous casework, fluted wall and a quiet central teaching recess.
    box((0,1.59,4.827),(8.27,3.16,.11),'453a2c')
    for x in [-3.91,-2.29,1.81,3.89]:
        box((x,1.56,4.66),(.105,3.12,.27),oak)
    for x in np.arange(-2.226,1.78,.076):
        box((x,1.964,4.704),(.042,2.36,.118),slat,mapped=False)
    box((-.22,1.933,4.589),(3.28,1.819,.047),walnut)
    for i in range(4):
        box((-.22+(i-1.5)*.808,1.93,4.543),(.801,1.75,.045),felt)
    box((-.22,2.861,4.552),(3.39,.043,.156),brass)
    box((-.22,2.835,4.551),(3.28,.012,.08),lamp)
    area((-.22,2.792,4.43),(-.22,2.05,4.6),3.17,.08,15,'ffdcaa')
    box((-.01,.075,4.538),(7.93,.15,.42),dark)
    box((-.01,.445,4.515),(7.987,.65,.52),walnut)
    for i in range(12):
        x=(i-5.5)*.662
        box((x,.444,4.238),(.656,.634,.042),oak)
        box((x,.713,4.21),(.106,.012,.026),trim,mapped=False)
    box((-.01,.806,4.509),(8.06,.058,.60),ash)
    # Shelving with clusters of books and ceramics rather than text or signs.
    for x,width in [(-3.108,1.47),(2.85,1.96)]:
        box((x,2.003,4.759),(width,2.28,.03),Surface('59594e',3))
        for i in range(4):
            y=1.31+i*.46
            box((x,y,4.553),(width,.047,.40),oak)
            box((x,y-.029,4.434),(width-.09,.012,.035),lamp)
            area((x,y-.055,4.44),(x,y-.306,4.72),width*.88,.065,4,'ffdeac')
        for i in range(5):
            y=.838+.46*i
            books(x-width*.45+(i%2)*width*.43, y,4.493, rng.randrange(5,10))
            side=x+width*(.26 if i%2==0 else -.26)
            if i in (0,3) or i==4 and x<0:
                vase(side,y,4.533,.20+.031*(i%3), 'd6c0a4' if i%2 else '537372')
            elif i==1 or i==4:
                for j in range(4):
                    box((side+j*.012,y+.024+.042*j,4.537),(.314,.040,.232),
                         ['564b3e','d3cabb','386363','afa383'][j],rot=.03*j,mapped=False)
                    box((side+j*.012,y+.023+.042*j,4.434),(.316,.027,.036),'deceac',mapped=False)
    # Elevation behind the participant. Paired fabric panels, teaching tables,
    # low cabinets and an inset entry give the observer an equally finished view.
    box((-.12,1.68,-3.445),(4.31,2.92,.097),walnut)
    for j in range(7):
        box((-.12+(j-3)*.60,1.72,-3.36),(.589,2.66,.075),Surface('8ca3a0' if j%2 else '829c9b',3))
    for s in [-1,1]:
        for k in range(14):
            box((-.10+s*(2.07+k*.058),1.65,-3.282),(.028,2.97,.084),slat,mapped=False)
    box((-.11,.392,-3.118),(5.64,.75,.55),oak)
    box((-.11,.788,-3.101),(5.72,.06,.60),ash)
    for j in range(8):
        box((-.11+(j-3.5)*.7,.397,-2.827),(.691,.684,.041),oak)
    for x in [-2.16,1.52]:
        books(x,.824,-3,7)
        vase(x+.48,.824,-3,.32,'305253')
    # Door with a recessed architrave. Right side wall has fabric and millwork.
    box((3.13,1.324,-3.408),(1.32,2.674,.122),trim)
    box((3.13,1.292,-3.309),(1.21,2.563,.078),walnut)
    box((3.40,1.73,-3.265),(.30,1.041,.032),dark)
    box((3.40,1.73,-3.246),(.24,.99,.01),'a5b7b3')
    cylinder((2.69,.959,-3.23),(2.69,1.27,-3.23),.014,brass)
    for z in (-2.53,-.78,.97,2.72):
        box((4.115,1.916,z),(.149,2.08,1.67),walnut)
        for k in [-1,0,1]:
            box((4.018,1.91,z+k*.534),(.08,1.989,.518),Surface('9baca6',3))
    box((3.964,.866,.52),(.21,.057,7.062),oak)
    for z in [-1.65,.10,1.85,3.60]:
        box((3.975,2.3,z),(.12,.42,.063),brass)
        box((3.91,2.30,z),(.042,.361,.049),lamp)
        area((3.84,2.32,z),(4.08,2.22,z),.29,.45,8,'ffe0b7')


def books(x,y,z,n):
    for _ in range(n):
        h=rng.uniform(.175,.292)
        w=rng.uniform(.023,.059)
        shade=rng.choice(['e7dfd2','ad7653','787664','444e50','c09260','3c5159','88989d','cec6a9'])
        box((x+w*.5,y+h*.5,z),(w,h,.183),shade,mapped=False)
        if rng.random()<.45:
            box((x+w*.5,y+h*.7,z-.092),(.65*w,.007,.002),brass,mapped=False)
        x+=w+.002


def vase(x,y,z,h,c):
    prev=None
    for y1,r in [(0,.165),(.09,.224),(.38,.29),(.51,.298),(.68,.25),(.83,.13),(1,.13)]:
        q=np.array([x,y+h*y1,z])
        if prev is not None:
            cylinder(prev,q,h*last,c,h*r,n=12,caps=False)
        last,prev=r,q
    cylinder((x,y+h-.015,z),(x,y+h-.013,z),h*.128,dark,n=12)

def workstation(x,z,yaw,seats=2):
    # Gently radiused desks with steel stretchers and laminated shells.
    width=1.56 if seats==2 else .96
    u = X*cos(yaw)-Z*sin(yaw)
    v = X*sin(yaw)+Z*cos(yaw)

    def pos(a,b,c):
        return np.array((x,b,z))+a*u+c*v

    def part(a,b,c,w,h,d,shade,mapped=None):
        box(pos(a,b,c),(w,h,d),shade,yaw,mapped)

    part(0,.735,0,width,.043,.66,oak)
    part(0,.758,0,width-.004,.008,.656,ash,True)
    part(0,.652,.22,width-.10,.064,.047,trim)
    for side in [-1,1]:
        d=side*(width/2-.084)
        part(d,.689,0,.065,.044,.56,dark)
        for j in [-1,1]:
            beam(pos(d,.695,j*.192),pos(d+.024*side,.025,j*.266),.037,.043,trim)
            part(d+.024*side,.014,j*.266,.045,.028,.047,black,False)
    # One closed pad and pencil on some desks. Desks never carry task cues.
    if x>0:
        part(.106,.774,.043,.256,.019,.315,'3e5358')
        part(.106,.777,.043,.245,.006,.319,'dad5c3')
        cylinder(pos(.283,.768,-.072),pos(.283,.768,.091),.005,brass,n=7)
    for center in ([-.381,.381] if seats==2 else [0]):
        offset=-rng.uniform(.53,.725)
        part(center,.438,offset,.442,.034,.415,walnut)
        part(center,.463,offset+.006,.436,.043,.392,fabric)
        for d in [-1,1]:
            for s in [-1,1]:
                cylinder(pos(center+d*.191,.018,offset+s*.186),pos(center+d*.149,.428,offset+s*.13),.013,trim,.016,n=9)
                part(center+d*.191,.014,offset+s*.186,.031,.026,.033,black,False)
            beam(pos(center+d*.172,.417,offset-.156),pos(center+d*.172,.777,offset-.223),.024,.026,trim)
        # The backrest is reclined ten degrees and upholstered on both sides.
        back=unit(Y-.167*v)
        forward=unit(v+.167*Y)
        p=pos(center,.739,offset-.206)
        box(p,(.459,.233,.038),oak,basis=(u,back,forward))
        for s in [-1,1]:
            box(p+s*forward*.021,(.431,.206,.019),fabric,basis=(u,back,forward))


def greenery(x,y,z,h,seed):
    rand=random.Random(seed)
    p=np.array([x,y,z])
    pot=h*.233
    cylinder(p,p+pot*Y,.094*h,'dad4bf',.132*h,n=26,caps=False)
    cylinder(p+pot*Y,p+(pot+.015)*Y,.133*h,'c2b9a1',n=26)
    cylinder(p+(pot+.016)*Y,p+(pot+.02)*Y,.122*h,'4e4337',n=26)
    for j in range(4):
        a=j*2+.32
        k=unit(X*cos(a)+Z*sin(a))
        base=p+Y*pot+k*.027
        q=base+h*(Y*(.75-j*.09)+k*.088)
        cylinder(base,q,.012*h,'6c5b3c',.002*h,n=6)
        for i in range(11):
            t=.20+i*.072
            start=base+(q-base)*t
            b=a+i*2.39
            d=cos(b)*X+sin(b)*Z
            size=h*rand.uniform(.110,.179)
            mid=start+size*(.43*d+Y*.27)
            cylinder(start,mid,.0032*h,'67774e',.001*h,n=4,caps=False)
            side=unit(np.cross(d,Y))
            w=rand.uniform(.19,.34)
            rise=rand.uniform(-.37,1.08)
            shade=rand.choice(['455628','6e8748','476339','799258','3f5836','526e4a'])
            # Three-dimensional lanceolate leaves with a centre fold.
            old=None
            for fraction in [0,.31,.67,1]:
                spread=max(.008,sin(pi*fraction)) * w*1.15
                m=mid+size*(d*fraction+Y*(rise*fraction-.55*fraction*fraction))
                pts=(m-size*(side*spread+Y*spread*.31),m,m+size*(side*spread-Y*spread*.31))
                if old is not None:
                    for s in (0,1):
                        quad=[old[s],pts[s],pts[s+1],old[s+1]]
                        faces.append(Face(quad,shade,False))
                old=pts


def board():
    # WritingArea remains the live Unity renderer at z=1.915. This shell,
    # frame and stand are part of the offline bake and do not intercept input.
    x,z=-.5,1.94
    box((x,1.55,z+.022),(1.491,1.194,.066),dark)
    box((x,1.55,z-.005),(1.462,1.153,.019),'b9c4bd')
    box((x,1.55,z-.011),(1.404,1.104,.011),'232f34')
    for s in (-1,1):
        box((x+s*.743,1.55,z+.005),(.018,1.193,.071),trim,mapped=False)
        box((x+s*.730,1.55,z-.025),(.007,1.16,.008),brass,mapped=False)
        box((x,1.55+s*.591,z+.005),(1.495,.02,.074),trim,mapped=False)
        box((x+s*.53,.671,z+.07),(.052,1.167,.061),trim)
        box((x+s*.53,.463,z+.05),(.063,.731,.077),dark)
        box((x+s*.53,.102,z+.042),(.083,.052,.486),trim)
        for t in (-1,1):
            a=np.array((x+s*.53,.046,z+.04+t*.19))
            cylinder(a-X*.021,a+X*.021,.0395,black,n=16)
            cylinder(a-X*.023,a+X*.023,.022,trim,n=16)
            cylinder(a+Y*.027,a+Y*.054,.012,trim,n=9)
    box((x,.519,z+.064),(1.032,.054,.048),trim)
    box((x,.945,z-.039),(1.494,.019,.126),trim)
    box((x,.957,z-.098),(1.493,.02,.009),'a9b6af',mapped=False)
    for a in [-.537,-.366]:
        c=np.array([x+a,.966,z-.065])
        cylinder(c,c+X*.128,.009,'dadcd6',n=10)
        cylinder(c,c+X*.033,.010,dark,n=10)



def create():
    faces.clear()
    lights.clear()
    rng.seed(3261)
    walls()
    elevation()
    mark=len(faces)
    board()
    for face in faces[mark:]:
        face.board=True
    for i in (-1,1):
        workstation(i*2.61,.308,-i*.43)
        workstation(i*2.36,2.161,-i*.49,1)
        workstation(i*2.34,-1.41,-i*.228)
    workstation(-.04,-1.86,.02)
    greenery(2.934,.0,3.6,1.763,919)
    greenery(-2.326,.0,3.535,1.736,348)
    greenery(-3.55,.0,-2.581,1.728,416)
    greenery(3.741,.0,-2.443,1.829,252)
    greenery(-1.318,.84,4.48,.718,198)
    greenery(-1.745,.83,-3.058,.608,201)
    return faces, lights
