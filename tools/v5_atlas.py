"""Compile the backend atlas offline, no raster or GIS library at runtime.

python -B tools/v5_atlas.py                       # verify committed data and C#
/usr/bin/python3 -B tools/v5_atlas.py --sources PATH [--write]

PATH contains geon.get (GeoNames CN.zip), places.get (cities5000.zip),
h10g.bin (NOAA GLOBE v1) and mingshi/40.txt ... 46.txt (pinned revisions).
Use pyproj only for the original source reconstruction. Straight segments
are estimated itineraries. The test against modern ocean pixels cannot prove
that a historical river or pass was traversable.
"""
from __future__ import annotations
import argparse
import csv
from decimal import Decimal
import hashlib
import html
import io
import json
import mmap
from pathlib import Path
import re
import struct
import zipfile

ROOT = Path(__file__).resolve().parents[1]
DATA = ROOT/"tools/atlas"
CORE = ROOT/"src/MingMo.Core"
TARGET = CORE/"Spatial/AtlasRows.cs"
MODES = {"road", "canal", "ferry", "up", "down", "estuary", "sea"}
REVERSE = {"up":"down", "down":"up"}
DEM = "1f2ea14b34f0b1bf9205afe4b1193d6597791b59890219e4a9179d58e912409f"
ID = re.compile(r"[a-z][a-z0-9_]{0,39}")
SOURCES = {"cn":("geon.get","CN.txt"), "cities":("places.get","cities5000.txt")}
SCHEMA = {
    "volumes":"chapter work revision url",
    "sites":"id label geonames source lon_e5 lat_e5 country group role gazetteer",
    "corridors":"origin destination itinerary",
    "links":"from mode to",
    "segments":"from mode to metres samples nonocean relief_m rough_m",
}


def require(condition,why):
    if not condition:
        raise ValueError(why)


def rows(folder,name):
    with (folder/(name+".csv")).open(encoding="utf-8",newline="") as f:
        reader=csv.DictReader(f,strict=True)
        require(reader.fieldnames==SCHEMA[name].split(),f"wrong columns for {name}")
        for row in reader:
            require(None not in row and all(x is not None and x.strip()==x and
                    all(ch.isprintable() for ch in x) for x in row.values()),f"invalid row in {name}")
            yield row


def coverage():
    """Read the existing declarations. A runtime check also binds the actual Opening."""
    raw=(CORE/"OpeningRows.cs").read_text(encoding="utf8")
    text=raw+(CORE/"Geography.cs").read_text(encoding="utf8")
    declared_groups=re.findall(r'Geography\.Region\(o,\s*"(\w+)"',raw)
    groups=set(declared_groups)
    declarations=re.findall(r'Connect\(o,\s*"(\w+)",\s*"(\w+)",\s*(\d+),\s*(\d+)\)',text)
    links={frozenset((a,b)):(int(capacity),int(days)) for a,b,capacity,days in declarations}
    require(groups and len(groups)==len(declared_groups)==raw.count("Geography.Region(o,"),
            "duplicate or unparsed opening region")
    require(links and len(links)==len(declarations)==text.count("Connect(o,") and
            all(len(pair)==2 and min(values)>0 for pair,values in links.items()) and
            set().union(*links)==groups,"reconcile the new opening geography")
    return groups,links


def canonical(a,m,b):
    return (a,m,b) if a<b else (b,REVERSE.get(m,m),a)


def read(folder=DATA):
    groups,corridors=coverage()
    sources={v["chapter"]:v for v in rows(folder,"volumes")}
    require(set(sources)==set(map(str,range(40,47))),"missing source volume")
    for row in sources.values():
        require(row["revision"].isdigit() and row["url"]=="https://zh.wikisource.org/w/index.php?oldid="+row["revision"],
                "unversioned geography source")
    sites,geonames,hubs={},set(),{}
    for s in rows(folder,"sites"):
        key=s["id"]
        require(key not in sites and ID.fullmatch(key) and s["label"],f"bad site {key}")
        require(9500000<=int(s["lon_e5"])<13500000 and 1500000<=int(s["lat_e5"])<5000000,key)
        if s["role"]=="sea":
            require(s["source"]=="scenario" and not any(s[k] for k in ("group","country","geonames","gazetteer")),
                    "sea points are synthetic waypoints")
        else:
            n=s["geonames"]
            require(s["source"] in SOURCES and n.isdigit() and n not in geonames and int(n)>0 and
                    s["role"] in ("hub","local","station","port") and s["group"] in groups and
                    s["country"] in ("CN","KP","KR","MN"),"bad or duplicated gazetteer binding "+key)
            geonames.add(n)
            if s["role"]=="hub":
                require(s["group"] not in hubs,"duplicate regional access point")
                hubs[s["group"]]=key
            if s["gazetteer"]:
                vol,sep,needle=s["gazetteer"].partition("/")
                require(sep and vol in sources and 1<=len(needle)<36,"bad reference for "+key)
        sites[key]=s
    require(set(hubs)==groups,"missing access point")
    lines,edges={},set()
    graph={k:set() for k in sites}
    def add(a,mode,b):
        require(mode in MODES and a in sites and b in sites and a!=b,f"invalid leg {a} {mode} {b}")
        offshore=sum(sites[k]["role"]=="sea" for k in (a,b))
        require((offshore==2 and mode=="sea") or (offshore==1 and mode=="estuary")
                or (offshore==0 and mode not in ("sea","estuary")),f"missing transfer {a}/{b}")
        graph[a].add(b)
        graph[b].add(a)
        edges.add(canonical(a,mode,b))
    for path in rows(folder,"corridors"):
        a,b=path["origin"],path["destination"]
        keys=frozenset((a,b))
        require(keys in corridors,"unknown or repeated corridor "+a+":"+b)
        corridors.pop(keys)
        nodes=path["itinerary"].split()
        require(len(nodes)>1 and nodes[0]==hubs[a],f"wrong endpoint for {a}")
        seen={nodes[0]}
        last=nodes[0]
        for leg in nodes[1:]:
            mode,_,to=leg.partition("/")
            require(to not in seen,f"cyclic itinerary {a} {b}")
            add(last,mode,to)
            seen.add(to)
            last=to
        require(last==hubs[b],f"wrong endpoint for {b}")
        lines[(a,b)]=path["itinerary"]
    require(not corridors,"missing regional corridor")
    for extra in rows(folder,"links"):
        a,mode,b=extra.values()
        require(canonical(a,mode,b) not in edges,"duplicate side connection")
        add(a,mode,b)
    frontier=[min(sites)]
    reached=set()
    while frontier:
        k=frontier.pop()
        if k in reached:
            continue
        reached.add(k)
        frontier.extend(graph[k]-reached)
    require(reached==set(sites),"disconnected locations "+str(sorted(set(sites)-reached)))
    return sites,lines,edges


def check_surface(mode,total,land):
    require(mode in MODES and total>=2 and 0<=land<=total,"invalid sample count")
    if mode=="sea":
        require(land==0,"open sea crosses land")
    if mode in ("road","canal","up","down"):
        require(land==total,"inland link crosses ocean")


def verify_sources(source,sites,folder):
    for name,(file,member) in SOURCES.items():
        pending={r["geonames"]:r for r in sites.values() if r["source"]==name}
        with zipfile.ZipFile(source/file) as z, z.open(member) as data:
            for raw in data:
                gid=raw.partition(b"\t")[0].decode("ascii")
                if gid not in pending:
                    continue
                rec=pending.pop(gid)
                fields=raw.decode("utf-8").split("\t")
                coords=[int(Decimal(fields[i])*100000) for i in (5,4)]
                require(fields[6]=="P" and fields[8]==rec["country"] and
                        coords==[int(rec[k]) for k in ("lon_e5","lat_e5")],"GeoNames drift at "+gid)
        require(not pending,"missing GeoNames entries "+str(list(pending)))
    for v in rows(folder,"volumes"):
        vol=v["chapter"]
        doc=(source/"mingshi"/(vol+".txt")).read_text(encoding="utf-8")
        require('"wgRevisionId":'+v["revision"]+',' in doc,"revision changed "+vol)
        section=doc.split('id="mw-content-text"',1)[1].split('class="printfooter"',1)[0]
        body=html.unescape(re.sub(r"<[^>]+>","",section))
        for r in sites.values():
            if r["gazetteer"].startswith(vol+"/"):
                require(r["gazetteer"].partition("/")[2] in body,"unlocated name "+r["id"])


def measure(source,sites,edges):
    from pyproj import Geod
    crs=Geod(ellps="WGS84")
    points={k:(int(s["lon_e5"])/1e5,int(s["lat_e5"])/1e5) for k,s in sites.items()}
    with (source/"h10g.bin").open("rb") as fd, mmap.mmap(fd.fileno(),0,access=mmap.ACCESS_READ) as tile:
        require(hashlib.sha256(tile).hexdigest()==DEM,"source terrain changed")
        def sample(pos):
            x,y=pos
            row,col=int((50-y)*120),int((x-90)*120)
            require(0<=row<6000 and 0<=col<10800,"DEM extent")
            return struct.unpack_from("<h",tile,2*(row*10800+col))[0]
        for k,s in sites.items():
            require((sample(points[k])==-500)==(s["role"]=="sea"),"incorrect coast side "+k)
        for a,m,b in sorted(edges):
            x,y=points[a],points[b]
            metres=round(crs.inv(*x,*y)[2])
            count=max(1,(metres+499)//500)
            samples=[x]+(crs.npts(*x,*y,count-1) if count>1 else [])+[y]
            heights=[h for h in map(sample,samples) if h!=-500]
            try:
                check_surface(m,len(samples),len(heights))
            except ValueError as e:
                raise ValueError(f"{a} {m} {b}: {e}, {len(heights)}/{len(samples)}") from e
            relief=max(heights,default=0)-min(heights,default=0)
            # A smoothed profile avoids pricing every pixel boundary as a hill.
            # Model impedance only. Neither cumulative ascent nor surveyed road grade.
            bins=[round(sum(heights[i:i+10])/len(heights[i:i+10])) for i in range(0,len(heights),10)]
            rough=sum(abs(u-v) for u,v in zip(bins,bins[1:]))
            yield a,m,b,metres,len(samples),len(heights),relief,rough


def quote(s):
    return json.dumps(s,ensure_ascii=False)


def segment_table(edges,segments):
    items={}
    for r in segments:
        a,mode,b,*stats=r.values()
        key=(a,mode,b)
        require(key in edges and key not in items,"missing or duplicate link "+str(key))
        n,total,land,relief,rough=map(int,stats)
        require(0<n<=1500000 and total==(n+499)//500+1 and 0<=relief<=10000 and 0<=rough<=500000,
                "impossible terrain profile")
        check_surface(mode,total,land)
        items[key]=(n,total,land,relief,rough)
    require(set(items)==edges,"incomplete segment table")
    return items


def generate(folder,sites,lines,edges,segments):
    items=segment_table(edges,segments)
    digest=hashlib.sha256()
    for name in sorted(SCHEMA):
        digest.update((folder/(name+".csv")).read_bytes().replace(b"\r\n",b"\n"))
    out=["// Generated offline by tools/v5_atlas.py. See tools/atlas/sources.json for attribution.",
         "namespace MingMo.Core.Spatial","{","    internal sealed partial class Atlas","    {",
         '        internal const string DataHash = "'+digest.hexdigest()+'";',
         "        private void Populate()","        {"]
    def emit(fn,*args):
        out.append("            "+fn+"("+",".join(quote(x) for x in args)+");")
    for k,s in sorted(sites.items()):
        emit("Place",k,s["label"],int(s["geonames"] or 0),int(s["lon_e5"]),int(s["lat_e5"]),s["group"],s["role"],s["gazetteer"])
    for key,v in sorted(items.items()):
        emit("Segment",*key,*v)
    for (a,b),line in sorted(lines.items()):
        emit("Line",a,b,line)
    return "\n".join(out+["        }","    }","}",""])


def verify(folder=DATA,source=None,write=False):
    sites,lines,edges=read(folder)
    if source is not None:
        verify_sources(source,sites,folder)
        generated=list(measure(source,sites,edges))
        if write:
            with (folder/"segments.csv").open("w",encoding="utf8",newline="") as f:
                writer=csv.writer(f,lineterminator="\n")
                writer.writerow(SCHEMA["segments"].split())
                writer.writerows(generated)
        require([list(r.values()) for r in rows(folder,"segments")]==[list(map(str,x)) for x in generated],
                "different geometry: recheck source snapshots")
    result=generate(folder,sites,lines,edges,rows(folder,"segments"))
    if write:
        require(source is not None,"rebuild from checked sources")
        TARGET.write_text(result,encoding="utf8")
    else:
        require(result==TARGET.read_text(encoding="utf8"),"compiled atlas differs from its sources")
    return result


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--sources",type=Path)
    p.add_argument("--write",action="store_true")
    args=p.parse_args()
    out=verify(DATA,args.sources,args.write)
    print(out.splitlines()[5].strip())
    print(*map(len,read()),"sites, regional itineraries, physical segments")
