"""W11. Hold the observation window, seed and opening fixed across 13 actual worlds.

  python -B tools/v5_compound.py --out ../w11 --days 365 --seeds 0 1
  python -B tools/v5_compound.py --out ../w11 --days 270 --seeds 0 --cached-only

Run the entire world. Count actual unmet residential food units once, after
substitutes. Express them in opening local daily rations, using exact fractions
until after pairing. Neither an identity panel nor a historical calibration.
"""
from __future__ import annotations

import argparse
from collections import Counter
from fractions import Fraction
import gzip
import hashlib
import itertools
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile

from core_source_inventory import core_source_digest, core_source_files
from v5_panel import (CORE, ROOT, closed_date, collection_name, copy_collection, digest,
                      matching_collection, require, write)

PROBE = ROOT / "tests/MingMo.Compound"
FACTORS = ("climate","credit","migration","office")
BITS = (1,2,4,8)
PAIRS = tuple(itertools.combinations(BITS,2))
MASKS = (0,*BITS,*(a+b for a,b in PAIRS),15,16)
SITES = frozenset("""central_plains jianghuai joseon later_jin liaodong lingnan middle_yangtze
                   nanjing north_china shaanxi_frontier shanxi shuntian sichuan songjiang
                   southeast southwest steppe suzhou xian""".split())
VIEWS = ("jianghuai","nanjing","other","world")
CUMULATIVE = ("births","deaths","incoming","outgoing")
SHA = re.compile(r"[a-f0-9]{64}")
START, END, LAST = 31,180,270


def window(mask, i):
    if mask != 16 and not mask & BITS[i]:
        return None
    shift = 30*i if mask == 16 else 0
    return START+shift, END+shift


def natural(*items):
    return all(type(x) is int and x >= 0 for x in items)


def pressures(record, held):
    """Reconstruct hits from removed opportunities, never defaults or intentions."""
    day, mask, h, e = (record[k] for k in ("day","mask","hits","evidence"))
    require(h.keys() == e.keys() == set(FACTORS) and natural(*h.values()),"pressure keys")
    for i,k in enumerate(FACTORS):
        span = window(mask,i)
        if not span or not span[0] <= day <= span[1] or (i in (1,2) and day%30):
            require(not h[k] and e[k] == (None if i in (0,2) else []), "outside "+k)
    c = e["climate"]
    if c is not None:
        rain, prior, lost, net, rem = (c[k] for k in ("rain","prior","lost","net","rem"))
        require(c["basin"]=="huai_lower" and natural(rain,prior,lost,net,rem)
                and prior<10000 and divmod(rain*8500+prior,10000)==(lost,rem)
                and net+lost==rain, "recharge ledger")
    require(h["climate"]==(0 if c is None else c["lost"]), "recharge loss")
    lenders = set()
    for line in e["credit"]:
        require(line["lender"] and line["lender"] not in lenders and
                natural(line["before"],line["after"]) and line["after"]==0, "withdrawn credit")
        lenders.add(line["lender"])
    require(h["credit"] == sum(x["before"] for x in e["credit"]), "credit change")
    m = e["migration"]
    if m is not None:
        require(natural(m["before"],m["after"],m["pressure"],m["unsheltered"])
                and m["after"]==0,"departure opportunity")
    require(h["migration"]==(0 if m is None else m["before"]), "migration change")
    for item in e["office"]:
        name, sent, arrived, eligible = (item[k] for k in ("id","sent","arrived","eligible"))
        prior, times, first = held.get(name,(day-1,0,item))
        require(name and natural(sent,arrived,eligible) and sent<=arrived<=eligible<=day and
                prior<day and times<3 and first==item,"dated office hold")
        held[name] = day, times+1, first
    require(h["office"]==len(e["office"]),"office change")
    return h


def activity(row, prior, totals, releases, issued):
    day = row["day"]
    ev = row["events"]
    held={p["id"] for p in row["evidence"]["office"]}
    former={p["id"] for p in prior["evidence"]["office"]} if prior else set()
    for d in ev["released"]:
        k=d["id"]
        require(k in former and k not in releases and k not in held and d["topic"] and
                d["received"]==day and d["readable"]==day+1, "premature or duplicate release")
        releases.add(k)
        totals["released"]+=1
        totals["released/"+d["topic"]]+=1
    require(former-held <= releases and not held.intersection(releases), "unaccounted delayed mail")
    if day==0 or day%30:
        require(not ev["requests"] and not ev["loans"] and ev["migration"] is None,"outside economic close")
    for entries,value,metric in (("requests","limit","credit_requested"),("loans","silver","loan_dispatched")):
        for a in ev[entries]:
            key=(entries,a["id"])
            require(key not in issued and a["id"] and a["lender"] and natural(a[value]) and a[value],
                    "duplicate credit or loan")
            issued.add(key)
            totals[metric]+=a[value]
            totals[entries]+=1
    m=ev["migration"]
    if m is not None:
        require(natural(*m.values()) and m["applied"]<=m["search"] and
                m["search"]+m["retained"]+m["wait"]==m["demand"],"mobility choice")
        totals["mobility_closes"]+=1
        totals.update({"mobility_"+k:v for k,v in m.items()})


def daily(row, old, units):
    """Keep a common denominator. Do not silently discard a region on depopulation."""
    day = row["day"]
    require(row["regions"].keys()==SITES and natural(row["transit"]), "19 sites and transit")
    series = {}
    for site,b in row["regions"].items():
        require(natural(*(b[k] for k in ("opening","monthly","people","opened","need","consumed",
                                         "shortfall","grain","silver","substitute",*CUMULATIVE)))
                and b["opening"] and b["monthly"], "quantities "+site)
        if day==0:
            units[site] = (b["opening"],b["monthly"])
            require(not any(b[k] for k in (*CUMULATIVE,"need")), "opening flows "+site)
        else:
            a = old["regions"][site]
            require(all(b[k]>=a[k] for k in CUMULATIVE), "reversed cumulative "+site)
        require(units[site]==(b["opening"],b["monthly"]) and
                b["people"] == b["opening"]+b["births"]-b["deaths"]+b["incoming"]-b["outgoing"],
                "people custody "+site)
        require(b["substitute"]<=b["consumed"] and b["need"]==b["consumed"]+b["shortfall"],
                "meal settled once "+site)
        series[site]=Counter(gap_days=Fraction(b["shortfall"]*30*b["opening"],b["monthly"]),
                             gap=b["shortfall"],food=b["consumed"],substitute=b["substitute"],
                             exposed=b["opened"] if day else 0)
    require(sum(v["outgoing"]-v["incoming"] for v in row["regions"].values()) == row["transit"],
            "missing people in transit")
    for area, sites in (("other",SITES-set(VIEWS)),("world",SITES)):
        series[area]=Counter()
        for site in sites:
            series[area].update(series[site])
    return series


def passage(row, prior, units, seen, result):
    """Dispatch after a local meal. The arrival day's meal still travels with the party."""
    today, sent, arrived, pending = row["day"], Counter(), Counter(), {}
    previous = {p["id"]:p for p in prior["passage"] if not p["arrived"]} if prior else {}
    for p in row["passage"]:
        k, start, stop, src, dst, size = (p[key] for key in
                    ("id","sent","arrived","origin","destination","people"))
        need, food, gap = (p[key] for key in ("need","consumed","passage_shortfall"))
        require(k and src in units and dst in units and src!=dst and
                natural(start,stop,size,need,food,gap) and size and 0<start<=today and
                stop in (0,today) and need==food+gap,"journey")
        scale, carry = p["scale"], p["carry"]
        require(natural(scale,carry) and scale==30*units[src][0] and carry<scale,"journey meal scale")
        if start==today:
            require(k not in seen and not stop and not need and not carry,"double departure meal")
            seen.add(k)
            sent[src]+=size
        else:
            l = previous.pop(k,None)
            require(l and all(l[x]==p[x] for x in ("sent","people","origin","destination")),
                    "lost passage identity")
            require(divmod(l["carry"]+size*units[src][1],scale)==(need,carry),"passage carry")
            result.update(exposed=size, below_unit=size if not need else 0,
                          gap_days=Fraction(gap*30*units[src][0],units[src][1]),
                          gap=gap,food=food)
        if stop: arrived[dst]+=size
        else: pending[k]=size
    require(not previous and sum(pending.values())==row["transit"],"incomplete passage")
    if prior:
        for k,now in row["regions"].items():
            old=prior["regions"][k]
            require((now["incoming"]-old["incoming"],now["outgoing"]-old["outgoing"],now["opened"]) ==
                    (arrived[k],sent[k],old["people"]), "unmatched departure/arrival "+k)


def signature(row):
    # Keep the exported observables in scope even when an internal hash was reused.
    fields = {k:row[k] for k in row if k not in ("config","mask")}
    return hashlib.sha256(json.dumps(fields,sort_keys=True,separators=(",",":")).encode()).hexdigest()


def audit_arm(rows, mask, seed, days, source):
    require(mask in MASKS and days>=LAST,"incomplete observation window")
    totals, peaks, units, holds = {}, {}, {}, {}
    hits, when, unexposed, before = Counter(), {}, [], []
    seen, journeys = set(), Counter(gap_days=0,exposed=0,below_unit=0,gap=0,food=0)
    acts=Counter(requests=0,loans=0,credit_requested=0,loan_dispatched=0,released=0,
                 mobility_closes=0,mobility_applied=0,mobility_displaced=0,mobility_returning=0)
    periods={k:Counter() for k in ("D1-30","D31-180","D181-270","after_D270")}
    releases, issued = set(), set()
    prior, config, transit, end = None, None, 0, -1
    for d,r in enumerate(itertools.islice(rows,days+1)):
        try:
            if not d:
                config=r["config"]
            require(natural(r["mask"],r["day"]) and type(r["seed"]) is int and
                    (r["mask"],r["day"],r["seed"],r["source"],r["config"],r["date"]) ==
                    (mask,d,seed,source,config,closed_date(d)) and SHA.fullmatch(config),"arm identity")
            if d<START:
                require(SHA.fullmatch(r["fingerprint"]),"missing pre-pressure state")
                before.append(signature(r))
            for k,n in pressures(r,holds).items():
                if n:
                    when.setdefault(k,[d,d])[1]=d
                hits[k]+=n
            for site,measures in daily(r,prior,units).items():
                totals.setdefault(site,Counter()).update(measures)
                if d and (site not in peaks or measures["gap_days"]>peaks[site][0]):
                    peaks[site]=(measures["gap_days"],d)
            passage(r,prior,units,seen,journeys)
            trace=Counter()
            activity(r,prior,trace,releases,issued)
            acts.update(trace)
            if d:
                span="D1-30" if d<START else "D31-180" if d<=END else "D181-270" if d<=LAST else "after_D270"
                trace.update(departed=r["regions"]["jianghuai"]["outgoing"]-prior["regions"]["jianghuai"]["outgoing"])
                periods[span].update(trace)
            prior, end = r, d
            transit += r["transit"]
        except (ValueError,KeyError,TypeError,AttributeError) as exc:
            raise ValueError(f"mask {mask} D{d} {exc}") from exc
    require(end==days,"incomplete observation window")
    for i,k in enumerate(FACTORS):
        if window(mask,i) and not hits[k]:
            unexposed.append(k)
    for site,entry in totals.items():
        entry["peak_gap_days"],entry["peak_day"]=peaks[site]
        subset = (SITES if site=="world" else SITES-set(VIEWS) if site=="other" else [site])
        for col in ("opening","people","grain","silver",*CUMULATIVE):
            entry[col]=sum(prior["regions"][s][col] for s in subset)
    if days>LAST:
        require(holds.keys()==releases,"missing eventual message release")
    return dict(seed=seed,source=source,config=config,mask=mask,days=days,before=before,activity=acts,
                hits=hits,hit_span=when,unexposed=unexposed,areas=totals,periods=periods,
                passage=journeys,transit_at_end=prior["transit"],transit_day_closes=transit)


def compare(arms):
    require(arms.keys()==set(MASKS),"expected all 13 matched arms")
    base = arms[0]
    for mask,a in arms.items():
        require(a["mask"]==mask and all(a[k]==base[k] for k in ("seed","source","days","before")),
                "different seed, window or world before pressure, arm "+str(mask))
        require(all(a["areas"][site]["opening"]==base["areas"][site]["opening"] for site in SITES),
                "opening populations")
    require(len({x["config"] for x in arms.values()})==len(MASKS),"duplicate configuration")
    def effect(terms):
        return {v:{k:sum(q*arms[n]["areas"][v][k] for n,q in terms)
                   for k in ("gap_days","peak_gap_days","gap","exposed","substitute",
                             "deaths","people","outgoing","incoming")} for v in base["areas"]}
    joint = {FACTORS[BITS.index(a)]+"+"+FACTORS[BITS.index(b)]:
             effect([(a+b,1),(a,-1),(b,-1),(0,1)]) for a,b in PAIRS}
    absent={str(k):a["unexposed"] for k,a in arms.items() if a["unexposed"]}
    return dict(activated=not absent,unexposed=absent,joint=joint,
                vs_control={str(m):effect([(m,1),(0,-1)]) for m in MASKS[1:]},
                staggered_minus_simultaneous=effect([(16,1),(15,-1)]))


def identity(mask,seed):
    runner = hashlib.sha256()
    for name,file in [("Core.csproj",CORE/"MingMo.Core.csproj"),
                      ("Compound.csproj",PROBE/"MingMo.Compound.csproj"),*core_source_files(PROBE)]:
        runner.update(name.encode()+b"\0"+file.read_bytes()+b"\0")
    return dict(case=f"w11-{mask}",seed=seed,baseline="daily-world-v5",whole=True,start_year=1627,
                core_sha256=core_source_digest(CORE),runner_sha256=runner.hexdigest())


def read(path,key,days,mask):
    with gzip.open(path,"rt",encoding="utf-8") as f:
        result = audit_arm(map(json.loads,f),mask,key["seed"],days,key["core_sha256"])
    return dict(result,raw=path.name,raw_sha256=digest(path))


def observe(out,days,seed,cache=None,cached_only=False):
    """Audit every selected day even for already collected, longer arms."""
    arms, built = {}, False
    for mask in MASKS:
        key = identity(mask,seed)
        match = matching_collection(out,key,days)
        if not match and cache and cache!=out:
            hit = matching_collection(cache,key,days)
            if hit:
                match = copy_collection(*hit,out),hit[1]
        if match:
            arm = read(match[0],key,days,mask)
            require(arm["raw_sha256"]==match[1]["raw_sha256"],"archive changed during read")
        else:
            require(not cached_only, f"matching sample required for mask {mask}, seed {seed}")
            if not built:
                subprocess.run(["dotnet","build","-c","Release",str(PROBE)],cwd=ROOT,check=True)
                built = True
            with tempfile.TemporaryDirectory(dir=out) as folder:
                tmp = Path(folder)/"days.jsonl.gz"
                subprocess.run(["dotnet",str(PROBE/"bin/Release/net8.0/MingMo.Compound.dll"),
                                str(mask),str(seed),str(days),str(tmp)],cwd=ROOT,check=True)
                require(identity(mask,seed)==key,"changed study inputs")
                arm = read(tmp,key,days,mask)
                sha=arm["raw_sha256"]
                name=collection_name(key,days,sha)
                raw=out/(name+".jsonl.gz")
                tmp.replace(raw)
                arm["raw"]=raw.name
                info=dict(key,days=days,raw_sha256=sha,interrupted=False)
                write(out/(name+".manifest.json"),info)
                if cache and out!=cache:
                    cache.mkdir(parents=True,exist_ok=True)
                    copy_collection(raw,info,cache)
        arms[mask]=dict(arm,reused=bool(match))
        print(seed,mask,"re-audited" if match else "collected",dict(arm["hits"]),
              "gap days",round(float(arm["areas"]["world"]["gap_days"]),3),flush=True)
    return dict(seed=seed,arms=arms,**compare(arms))


def present(obj):
    # Round once for display, after all differences and cross-seed comparisons.
    if isinstance(obj,Fraction):
        return int(obj) if obj.denominator==1 else round(float(obj),6)
    if isinstance(obj,dict):
        return {str(k):present(v) for k,v in sorted(obj.items())}
    if isinstance(obj,(list,tuple)):
        return [present(v) for v in obj]
    return obj


def summary(trials,days):
    import statistics
    paired={}
    for name in trials[0]["joint"]:
        paired[name]={}
        for area in VIEWS:
            values=[t["joint"][name][area]["gap_days"] for t in trials]
            paired[name][area]=dict(pairs=len(values),min=min(values),max=max(values),
                                    median=statistics.median(values),values=values)
    return present(dict(days=days,through_date=closed_date(days),auditor_sha256=digest(Path(__file__)),
        factors={k:dict(bit=BITS[i],simultaneous=window(15,i),staggered=window(16,i))
                 for i,k in enumerate(FACTORS)},
        design=[
            "Synthetic 1627 opening. Fixed areas cover all 19 sites. Jianghuai is treated, Nanjing a connected candidate.",
            "D0 is the opening. D1 through the stated close count once. D0–30 match before exposure.",
            "The outcome is actual residential shortage after substitutes, in local opening daily rations.",
            "gap_days = sum(shortfall * 30 * opening population / opening monthly need) over sites and days.",
            "Peak uses the same day's area sum. Values use exact fractions before display rounding to 6 decimals.",
            "This is a fixed-geography comparison. Mobile and deceased people change exposure. No constant-person claim.",
            "Journey food and time below one unit are separate. Missing a debit does not establish a missed meal.",
            "Hits are lost recharge units, withdrawn credit offer limits, migration capacity removed and document-days of delay.",
            "A binding response is not inferred from a positive hit. Zero hits are listed as unexposed.",
            "Activity covers Jianghuai requests, dispatched loans, closed-period applications and held mail actually released.",
            "Applications may recur across periods. They are not unique applicants. Readable mail need not change decisions.",
            "For each seed, joint = Y(AB) - Y(A) - Y(B) + Y(0). Ranges are descriptive, not confidence intervals.",
            "Only total schedule differences are identified for the staggered arm, never a causal pair timing effect."],
        activated=all(t["activated"] for t in trials),paired=paired,trials=trials))


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--out",type=Path,required=True)
    p.add_argument("--cache-dir",type=Path)
    p.add_argument("--cached-only",action="store_true")
    p.add_argument("--days",type=int,default=365)
    p.add_argument("--seeds",type=int,nargs="+",default=[0])
    a=p.parse_args()
    if a.days<LAST or len(a.seeds)!=len(set(a.seeds)):
        p.error("Choose unique seeds and at least 270 days to cover every arm")
    os.umask(0o077)
    out=a.out.resolve()
    out.mkdir(parents=True,exist_ok=True)
    trials=[observe(out,a.days,s,a.cache_dir and a.cache_dir.resolve(),a.cached_only) for s in a.seeds]
    report=summary(trials,a.days)
    dest=out/f"compound-{a.days}.json"
    write(dest,report)
    print(dest)
    if not report["activated"]:
        raise SystemExit("Incomplete exposure. See unexposed masks. Do not treat a placebo as a joint test.")


if __name__=="__main__":
    main()
