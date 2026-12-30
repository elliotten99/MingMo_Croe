import {worldMap} from './atlas.js'

const $=id=>document.getElementById(id)
const fmt=v=>v==null?'未观测':typeof v==='number'?v.toLocaleString('zh-CN',{maximumFractionDigits:2}):v
const signed=v=>v>0?'+'+fmt(v):fmt(v)
const pad=n=>String(n).padStart(2,'0')
const esc=s=>String(s??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]))
const empty=x=>x==null?'未观测':fmt(x)
const hm=sec=>`${pad(Math.floor(sec/3600)%24)}:${pad(Math.floor(sec/60)%60)}`
const dayLength=86400
const nameOfKind={tax:'税银',relief:'赈济',investment:'公共投入',rent:'地租',trade:'商运',fiber_trade:'纤维交易',payment:'回款',service_access:'役务接驳',migration:'迁居',loan:'借贷'}
const activity={care:'照护',work:'出工',farm:'农作',rest:'休养',move:'迁居',food:'觅食',household:'家务'}
let state,atlas,sites,regions,map,side='a',topic='home',layer='region',area='jianghuai',spot='huai'
let busy=true,playing=false,stepTimer,toastTimer,autoStart=0
const track=()=>state[side]
const now=()=>track().now
const hub=id=>sites[regions[id]?.site]
const label=id=>hub(id)?.label||atlas.polities[id?.split(':')[1]]||'未标地点'
const where=id=>id?.startsWith('treasury:')?label(id)+' 库':label(id)
function toast(msg){
    clearTimeout(toastTimer);$('toast').textContent=msg;$('toast').hidden=false
    toastTimer=setTimeout(()=>$('toast').hidden=true,5800)
}
function tabs(name,key,active){
    for(const btn of $(name).querySelectorAll('button')){
        const chosen=btn.dataset[key]===active
        btn.classList.toggle('active',chosen);btn.setAttribute('aria-pressed',String(chosen))
    }
}
async function api(path,payload,raw=false){
    const response=await fetch('/api/'+path,payload===undefined?{}:{
        method:'POST',headers:{'Content-Type':'application/json','X-World-View':'1'},body:typeof payload==='string'?payload:JSON.stringify(payload)
    })
    if(!response.ok){
        const result=await response.json().catch(()=>({}))
        if(response.status===409){stop();setState(await api('world'))}
        throw new Error(result.message||'操作未完成，请重新读取世界。')
    }
    return raw?response.blob():response.json()
}
function setState(x,reset=false){
    if(x.atlas){
        atlas=x.atlas
        regions=Object.fromEntries(atlas.regions.map(r=>[r.Id,r]))
        sites=Object.fromEntries(atlas.sites.map(s=>[s.id,s]))
        map.setAtlas(atlas)
        $('area').replaceChildren(...atlas.regions.map(r=>new Option(`${label(r.Id)} · ${r.Label}`,r.Id)))
        $('extent').textContent=`${atlas.regions.length} 地区 · ${atlas.sites.length} 地点`
    }
    state=x
    if(reset||!x.b)side='a'
    if(!regions[area])area=atlas.regions[0].Id
    if(!sites[spot]||sites[spot].group!==area)spot=regions[area].site
    if(reset){topic='home';layer='region';$('inspector').scrollTop=0}
    render()
}
function status(){
    $('play').disabled=!state||busy&&!playing
    $('play').textContent=playing?'Ⅱ　暂停':'▶　运行'
    $('play').classList.toggle('playing',playing)
    for(const b of document.querySelectorAll('[data-days],#new,#save,#import,#config,#create'))b.disabled=busy||!state
    $('state').textContent=busy?playing?'正在演化 · 暂停将在本步结束时生效':'正在计算，请稍候…':
        playing?'持续推进中':state?`已暂停 · 已过 ${fmt(now().day)} 日 · 可切换地区查看`:'世界尚未连接'
}
function stop(){
    playing=false;clearTimeout(stepTimer);autoStart++;status()
}
async function action(task){
    if(busy)return
    busy=true;status()
    try{await task()}catch(e){stop(); toast(e.message||'操作失败，请确认本地程序仍在运行。')}
    finally{busy=false;status()}
}
async function advance(days){
    await action(async()=>{
        const target=now().second+Math.round(days*dayLength)
        const x=await api('step',{revision:state.revision,target})
        setState(x)
    })
}
async function tick(token){
    if(token!==autoStart||!playing)return
    await advance(Number($('speed').value))
    if(playing&&token===autoStart)stepTimer=setTimeout(()=>tick(token),310)
}
function select(id,site,center=false){
    if(!regions[id]){toast('此处只有地理参考点，尚未激活地区账户。');return}
    area=id;spot=site||regions[id].site
    $('inspector').scrollTop=0
    render(center)
}
function move(by){
    const list=Object.keys(regions),i=list.indexOf(area)
    select(list[(i+by+list.length)%list.length],null,true)
}

function render(center=false){
    const n=now(),c=n.calendar,t=n.totals,r=n.regions[area],s=sites[spot],date=c.gregorian_date
    $('term').textContent=`${c.solar_term||'节气未定'}　·　第 ${n.day+1} 日`
    $('date').textContent=date?date.replace('-', ' 年 ').replace('-', ' 月 ')+' 日':'历日未覆盖'
    $('clockText').textContent=`${c.double_hour?c.double_hour+'时 · ':''}${hm(n.second)}`
    $('toClose').textContent=`距经营期末 ${fmt(Math.ceil((n.clock.next_accounting_close-n.second)/dayLength))} 日`
    document.querySelector('.clockTrack i').style.width=(n.second%dayLength/dayLength*100)+'%'
    $('worldstats').innerHTML=[['全域人口',t.people],['粮食总存',t.grain],['银钱总量',t.silver]].map(
        ([k,v])=>`<div class="stat"><label>${k}</label><b>${fmt(v)}</b></div>`).join('')
    $('config').textContent=`${state.config.year} 年开局　·　种子 ${state.config.seed}　⌄`
    $('comparison').hidden=!state.b
    if(state.b){
        const mode=state.config.factor==='storage'?`初蓄增加 ${state.config.value} · 同一旱冻`:`延后取粮上限 ${state.config.value/100}%`
        $('branchLegend').textContent='乙组 '+mode
        const diff=k=>signed(state.b.now.totals[k]-state.a.now.totals[k])
        $('delta').textContent=`乙相对甲　人口 ${diff('people')}　存粮 ${diff('grain')}　${state.firstDifference?'地区首差第 '+state.firstDifference+' 日':'尚无已记录地区日差'}`
        tabs('branches','side',side)
    }
    $('area').value=area
    const meta=regions[area]
    $('profile').innerHTML=`<div class="place-title"><h2>${esc(s.label)}</h2><span class="badge">${esc(atlas.polities[r.controller]||'控制方未定')}</span></div>
        <div class="subtitle">${esc(meta.Label)} · ${spot===meta.site?'地区接入点':'参考点，以下为所属地区'}　${s.lon.toFixed(2)}° E　${s.lat.toFixed(2)}° N</div>
        <div class="kpis">${[['人口','people'],['粮食','grain'],['银钱','silver']].map(([k,key])=>`<div><small>${k}</small><b>${fmt(r[key])}</b>${state.b?`<em>乙 − 甲　${signed(state.b.now.regions[area][key]-state.a.now.regions[area][key])}</em>`:''}</div>`).join('')}</div>`
    tabs('topics','topic',topic);tabs('layers','layer',layer)
    $('legend').innerHTML=({region:'<i></i>地区接入点 <i class="rust"></i>所选地区与相连路线',people:'圆点大小表示地区人口',grain:'圆点大小表示地区粮食库存',soil:n.day||r.soil!=null?'圆点大小表示最近观测的土壤水量':'土壤水量尚未观测',routes:'<i></i>有占用的通路 <i class="rust"></i>有受阻方向'})[layer]
    map.update(n,area,spot,layer,center)
    facts();diary();status()
}
const row=(k,v)=>`<div class="row"><span>${k}</span><b>${empty(v)}</b></div>`
const heading=v=>`<h3>${v}</h3>`
const hint=v=>`<div class="hint">${v}</div>`
const link=id=>regions[id]?`<button class="link" data-id="${esc(id)}">${esc(label(id))}</button>`:esc(where(id))
const hours=v=>v==null?null:fmt(v/3600)+' 人时'
function chart(prop,caption){
    const days=track().days.slice(-30)
    if(days.length<2)return ''
    const values=days.map(d=>d.areas[area][prop])
    const low=Math.min(...values),high=Math.max(...values)
    const points=values.map((v,i)=>[Math.round(i*300/(values.length-1)),high===low?38:Math.round(65-(v-low)*57/(high-low))])
    const path=points.map(([x,y])=>x+','+y).join(' ')
    return heading(caption)+`<div class="ribbon"><span>第 ${days[0].day} 至 ${days.at(-1).day} 日</span><span>${fmt(low)} — ${fmt(high)}</span></div>
      <svg class="chart" viewBox="0 0 300 76" preserveAspectRatio="none" aria-label="${caption}逐日走势">
      <path d="M0 9H300M0 38H300M0 67H300" stroke="#d9dac9" stroke-dasharray="3 4"/>
      <polygon points="0,74 ${path} 300,74" fill="#176c5814"/>
      <polyline points="${path}" stroke-width="2" stroke="#1a6657" fill="none" stroke-linejoin="round"/>
      ${points.map(([x,y],i)=>`<circle cx="${x}" cy="${y}" r="2.4" fill="${i===values.length-1?'#9c3e2a':'#1a6657'}"><title>第 ${days[i].day} 日　${fmt(values[i])}</title></circle>`).join('')}</svg>`
}
function roads(){
    const edges=now().links.filter(e=>e.from===area)
    return heading(`相连地区 · ${edges.length}`)+edges.map(e=>row(link(e.to),`${e.disrupted?'受阻':e.days+' 日'}　<small>占用 ${e.used} · 基础 ${e.capacity}</small>`)).join('')+
        hint('时长取当前服务线路。占用为前一闭日的双向共用量，基础承载不代表可用余量。')
}
function detail(k,v,peerValue){
    return row(k,fmt(v)+(state.b&&typeof v==='number'&&typeof peerValue==='number'?` <em>另组 ${fmt(peerValue)}</em>`:''))
}
function facts(){
    const t=track(),n=t.now,p=t.period,r=n.regions[area],peer=state.b?state[side==='a'?'b':'a'].now.regions[area]:null
    const info=(name,key)=>detail(name,r[key],peer?.[key])
    const end=`第 ${n.day} 日结`
    let html=''
    if(topic==='home'){
        if(n.day){
            html+=heading('家庭与人口 · '+end)+row('进食 / 所需',`${fmt(r.eaten)} / ${fmt(r.need)}`)
                +info('可用整班','capacity')+info('照护占用','care')+row('出生 / 死亡',`${fmt(r.births)} / ${fmt(r.deaths)}`)
                +row('迁入 / 迁出',`${fmt(r.arrived)} / ${fmt(r.left)}`)+info('在学人数','students')
            if(activity[r.choice])html+=row('家庭取向',activity[r.choice])
            html+=chart('grain','地区存粮')+hint('统计区域人口与家庭群体，尚无逐人生活史。')
        }else html+=`<p>当前是开局。推进一天，查看各地实际进食、劳动和迁居。按「运行」可以连续观察。</p>`
        if(n.day<2)html+=roads()
    }
    if(topic==='field'){
        html+=heading('水与耕作')+info('流域蓄水','basinWater')+info('土壤水量','soil')+row('用水 / 需水',`${fmt(r.waterUsed)} / ${fmt(r.waterNeed)}`)+info('渠系承载','canal')
        if(r.fieldDay)html+=hint(`水量观测来自第 ${r.fieldDay} 日。`)
        html+=heading('生产与材料')+row('农作 / 作坊',`${fmt(hours(r.fieldSeconds))} / ${fmt(hours(r.shopSeconds))}`)+row('纤维 / 纱 / 布',`${r.fiber} / ${r.yarn} / ${r.cloth}`)
        html+=p?row(`第 ${p.day} 日入账产出`,p.production[area]):hint('首个经营期还未结束，暂无期末收成。')
        html+=chart('water','田间用水')
    }
    if(topic==='trade'){
        if(p){
            const flows=p.flows.filter(f=>f.from===area||f.to===area)
            html+=heading(`流转 · 第 ${p.day} 日截面`)
            for(const flow of flows){
                const to=flow.from===area?flow.to:flow.from
                const kind=nameOfKind[flow.kind]||'其他流转'
                const status=flow.stage==='settled'?'已结清':flow.stage==='in_transit'?'在途':'待确认'
                const quantity=flow.kind==='migration'?`人口 ${flow.people}`:flow.grain?`粮 ${flow.grain}`:flow.fiber?`纤维 ${flow.fiber}`:flow.silver?`银 ${flow.silver}`:''
                html+=row(`${flow.from===area?'往':'自'} ${link(to)} · ${kind}`,`${quantity} <small>${status}</small>`)
            }
            html+=hint(flows.length?'本期新发、结清及仍在途的记录。结清不代表已经消费。':'本期没有读到关联票据。')
        }else html+=`<p>每三十日可查看新发、在途和结清的运送。当前可查看路线和共用承载。</p>`
        html+=roads()
    }
    if(topic==='office'){
        html+=heading('地方治理')+row('控制方',esc(atlas.polities[r.controller]||'未知'))+row('征收方',esc(atlas.polities[r.collector]||'未知'))
        if(n.day)html+=info('到岗人手','service')+info('互助','mutual')
        if(p){
            const duties=p.duties.filter(d=>d.home===area||d.target===area)
            const orders=p.orders.filter(o=>o.recipient==='region:'+area)
            html+=heading(`政令与役务 · 第 ${p.day} 日截面`)
            for(const o of orders)html+=`<p>${esc(atlas.polities[o.actor.split(':')[1]]||'上级')}收到第 ${o.reportDay} 日回报，${o.readable?`第 ${o.readable} 日起可读，`:''}${o.sent?`第 ${o.sent} 日发出征令。`:'尚无发出日。'}是否执行需另看实绩。</p>`
            for(const d of duties)html+=row(`${link(d.home)} → ${link(d.target)}`,`实作 ${d.served} · 缺班 ${d.missing}`)
            if(!orders.length&&!duties.length)html+=hint('本期未见关联征令和役务。')
        }else html+=`<p>首个经营期结束后，可查看地方回报、征令和役务。收到命令与实际履行分开记录。</p>`
        html+=chart('people','地区人口')
    }
    $('facts').innerHTML=html
}
function diary(){
    const t=track(),n=t.now,local=$('scope').value==='local',days=t.days,rows=[]
    function add(id,day,text,target,important=false){
        if(!regions[id]||local&&id!==area||rows.length>=4)return
        rows.push(`<button data-id="${esc(id)}" data-open="${target}" class="event ${important?'important':''}"><strong>第 ${day} 日 · ${esc(label(id))}</strong>${text}</button>`)
    }
    for(let i=days.length-1;i>=0&&rows.length<4;i--){
        const d=days[i]
        for(const [id,x] of Object.entries(d.areas)){
            if(x.harvest>0)add(id,d.day,`本期入账产出 ${x.harvest}，存粮 ${x.grain}`,'field')
            if(x.arrived||x.left)add(id,d.day,`迁入 ${x.arrived}，迁出 ${x.left}，现有 ${x.people} 人`,'home')
            if(x.deaths||x.births)add(id,d.day,`出生 ${x.births}，死亡 ${x.deaths}，人口 ${x.people}`,'home',x.deaths>x.births)
            const old=days[i-1]?.areas[id]
            if(old&&!!old.shortfall!==!!x.shortfall)add(id,d.day,x.shortfall?`今日进食比所需少 ${x.shortfall}`:'今日进食已满足当日所需','home',x.shortfall>0)
        }
    }
    if(!rows.length&&days.length){
        const latest=days.at(-1),x=latest.areas[area]
        add(area,n.day,`实际进食 ${x.eaten}，存粮 ${x.grain}`,'home')
        add(area,n.day,`田间用水 ${x.water}，农作 ${hours(x.fieldSeconds)}`,'field')
    }
    if(!rows.length){
        const r=n.regions[area],routes=n.links.filter(e=>e.from===area)
        add(area,n.day,`地区人口 ${r.people}，存粮 ${r.grain}`,'home')
        add(area,n.day,`纤维 ${r.fiber}，纱 ${r.yarn}，布 ${r.cloth}`,'field')
        add(area,n.day,`可查看 ${routes.length} 条对外服务线路`,'trade')
        add(area,n.day,`现由${esc(atlas.polities[r.controller]||'未明机构')}管辖`,'office')
    }
    $('since').textContent=days.length?`近 ${days.length} 日 · 点选查看`:(n.day?'此时存档截面':'开局截面')
    $('moments').innerHTML=rows.join('')
}
const factor=$('factor'),amount=$('amount')
function parameter(reset=false){
    const water=factor.value==='storage'
    $('vary').hidden=factor.value===''
    $('year').disabled=water
    if(water)$('year').value='1627'
    amount.max=water?81:100
    if(reset)amount.value=water?40:33
    $('amountText').textContent=water?`${amount.value} 水量单位`:`${amount.value}%`
    $('amountlabel').textContent=water?'乙组增加的初蓄水量':'乙组最多可延后取用'
    $('method').textContent=water?'两组都从 1627 年开始，施加相同的合成旱冻条件。甲组按原蓄水量开局，乙组只增加初蓄。效果由后续用水和生产决定。':factor.value?
        '甲组上限为 0。乙组家庭可根据到收获前的供给，决定是否将部分取粮留到以后。上限不等于实际少吃的比例。':
        '各地依据已有禀赋开始运行。相同的开局、种子与条件可重现同一过程。'
}
async function boot(){
    const [terrain,x]=await Promise.all([api('terrain'),api('world')])
    map=worldMap(terrain,select)
    for(let year=1627;year<=1644;year++)$('year').add(new Option(year+' 年',year))
    setState(x);busy=false;status()
    $('play').onclick=()=>{if(playing)return stop();playing=true;status();tick(++autoStart)}
    for(const b of document.querySelectorAll('[data-days]'))b.onclick=()=>{stop();advance(Number(b.dataset.days))}
    $('prev').onclick=()=>move(-1);$('next').onclick=()=>move(1)
    $('area').onchange=e=>select(e.target.value,null,true)
    $('scope').onchange=diary
    for(const b of $('topics').children)b.onclick=()=>{topic=b.dataset.topic;render()}
    for(const b of $('layers').children)b.onclick=()=>{layer=b.dataset.layer;render()}
    for(const b of $('branches').children)b.onclick=()=>{side=b.dataset.side;render()}
    for(const node of [$('moments'),$('facts')])node.onclick=e=>{
        const b=e.target.closest('[data-id]')
        if(!b)return
        if(b.dataset.open)topic=b.dataset.open
        select(b.dataset.id,null,true)
    }
    for(const btn of document.querySelectorAll('[data-close]'))btn.onclick=()=>btn.closest('dialog').close()
    $('help').onclick=()=>{stop();$('intro').showModal()}
    $('new').onclick=$('config').onclick=()=>{
        stop()
        $('year').value=state.config.year;$('seed').value=state.config.seed
        factor.value=state.config.factor;parameter(true)
        if(factor.value&&state.config.value){amount.value=factor.value==='pacing'?state.config.value/100:state.config.value;parameter()}
        $('setup').showModal()
    }
    factor.onchange=()=>parameter(true);amount.oninput=()=>parameter()
    $('random').onclick=()=>{$('seed').value=Math.floor(Math.random()*2147483647)}
    $('startform').onsubmit=e=>{
        e.preventDefault()
        const body={year:Number($('year').value),seed:Number($('seed').value),factor:factor.value,
            value:factor.value?Number(amount.value)*(factor.value==='pacing'?100:1):0}
        $('setup').close()
        action(async()=>{const r=await api('new?revision='+state.revision,body);setState(r,true);$('fit').click()})
    }
    $('import').onclick=()=>{stop();$('upload').click()}
    $('upload').onchange=e=>{
        const file=e.target.files[0];e.target.value=''
        if(!file)return
        if(!confirm('读档将替换当前世界，未保存的进度会丢失。继续读档？'))return
        action(async()=>{
            const r=await api('load?revision='+state.revision,await file.text())
            setState(r,true);$('fit').click();toast('已恢复到原存档时刻')
        })
    }
    $('save').onclick=()=>{
        stop()
        action(async()=>{
            const blob=await api('save?revision='+state.revision,{},true)
            const link=document.createElement('a')
            link.href=URL.createObjectURL(blob)
            link.download=`明末-${state.config.year}-种子${state.config.seed}-${now().second}秒.mmworld`
            link.click();setTimeout(()=>URL.revokeObjectURL(link.href),10000)
        })
    }
    document.addEventListener('keydown',e=>{
        if(e.code==='Space'&&!document.querySelector('dialog[open]')&&!['INPUT','SELECT','BUTTON'].includes(e.target.tagName)){
            e.preventDefault();$('play').click()
        }
    })
    document.addEventListener('visibilitychange',()=>{if(document.hidden)stop()})
}
boot().catch(error=>{$('state').textContent='暂时无法读取世界，请确认程序在运行后刷新。';toast(error.message)})

