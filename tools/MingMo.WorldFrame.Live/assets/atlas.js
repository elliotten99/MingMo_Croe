const $=id=>document.getElementById(id)
const clamp=(x,l,h)=>Math.max(l,Math.min(h,x))
const fmt=x=>x==null?'尚无记录':x.toLocaleString('zh-CN')
const fields={people:'人口',grain:'存粮',soil:'土壤水量'}

// Shade the native quarter-degree GLOBE grid. No inferred administrative areas.
function relief(data) {
    const {width:w,height:h,cells}=data, scale=8
    const out=document.createElement('canvas')
    out.width=w*scale; out.height=h*scale
    const ctx=out.getContext('2d'), pixels=ctx.createImageData(out.width,out.height)
    function sample(x,y,offset) {
        x=clamp(x,0,w-1.001); y=clamp(y,0,h-1.001)
        const col=Math.floor(x), row=Math.floor(y), k=2*(row*w+col)+offset
        const dx=x-col,dy=y-row,south=cells[k]*(1-dx)+cells[k+2]*dx, north=cells[k+w*2]*(1-dx)+cells[k+w*2+2]*dx
        return south*(1-dy)+north*dy
    }
    const bands=[[0,225,223,185],[180,201,210,165],[620,152,182,136],[1300,135,162,124],[2500,176,166,126],[4900,208,186,151],[9000,241,235,214]]
    for(let j=0,k=0;j<out.height;j++)for(let i=0;i<out.width;i++,k+=4) {
        const x=(i+.5)/scale-.5,y=h-.5-(j+.5)/scale
        const z=sample(x,y,1),land=sample(x,y,0)/10000
        let a=0
        while(a<bands.length-2 && z>bands[a+1][0]) a++
        const lower=bands[a],upper=bands[a+1],t=clamp((z-lower[0])/(upper[0]-lower[0]),0,1)
        const dH=sample(x+.52,y-.52,1)-sample(x-.52,y+.52,1)
        const shade=Math.tanh(dH/700)*29,coast=clamp((land-.4)*5,0,1)
        const sea=[158,197,196],shelf=7+Math.min(1,land*3)*12
        const edge=land>.405&&land<.59 ? -19 : 0
        for(let c=0;c<3;c++)pixels.data[k+c]=(lower[c+1]+(upper[c+1]-lower[c+1])*t+shade)*coast+(sea[c]+shelf)*(1-coast)+edge
        pixels.data[k+3]=255
    }
    ctx.putImageData(pixels,0,0)
    return out
}

export function worldMap(terrain,choose) {
    const c=$('map'),g=c.getContext('2d'),tip=$('tip'),bg=relief(terrain)
    const right=terrain.west+terrain.width*terrain.step, top=terrain.south+terrain.height*terrain.step
    let atlas,now,selected,spot,layer='region',w=0,h=0,ratio=1,zoom=1,lon=115.3,lat=32.3
    let sx,sy,drag=null,labels=[],nodes=[],places={},focus=null,traffic=[]
    function resize() {
        w=c.clientWidth; h=c.clientHeight; ratio=Math.min(2,devicePixelRatio||1)
        c.width=Math.round(w*ratio);c.height=Math.round(h*ratio)
        g.setTransform(ratio,0,0,ratio,0,0)
        draw()
    }
    function project(s) {return [(s.lon-lon)*sx+w/2,(lat-s.lat)*sy+h/2]}
    function line(x,y,u,v,color,width=1) {
        g.strokeStyle=color;g.lineWidth=width;g.beginPath();g.moveTo(x,y);g.lineTo(u,v);g.stroke()
    }
    function dot(x,y,r,color,stroke,width=1) {
        g.beginPath();g.arc(x,y,r,0,Math.PI*2);g.fillStyle=color;g.fill()
        if(stroke){g.lineWidth=width;g.strokeStyle=stroke;g.stroke()}
    }
    function updateScale() {
        sy=zoom*Math.max(h/35, Math.min((h-125)/20,(w-48)/20.5))
        sx=zoom*Math.max(w/40,Math.min(.88*sy/zoom,(w-54)/24))
        lon=clamp(lon,terrain.west+w/(2*sx),right-w/(2*sx))
        lat=clamp(lat,terrain.south+h/(2*sy),top-h/(2*sy))
    }
    function draw() {
        if(!now||!w)return
        updateScale()
        const [left,yTop]=project({lon:terrain.west,lat:top})
        g.clearRect(0,0,w,h)
        g.drawImage(bg,left,yTop,sx*terrain.width*terrain.step,sy*terrain.height*terrain.step)
        g.lineJoin='round';g.lineCap='round';g.setLineDash([])
        g.fillStyle='#274a434d';g.font='10px Georgia';g.textAlign='left';g.textBaseline='middle'
        for(let x=terrain.west;x<=right;x+=5) {
            const [px]=project({lon:x,lat})
            line(px,0,px,h,'#4652411a',.7)
            if(px<w-48&&px>370)g.fillText(x+'° E',px+4,12)
        }
        for(let y=terrain.south;y<top;y+=5){
            const [,py]=project({lon,lat:y})
            line(0,py,w,py,'#4652411a',.7)
            if(py>116&&py<h-42)g.fillText(y+'° N',6,py-8)
        }
        const related=new Set(),used=new Set(),stopped=new Set()
        for(const edge of now.links)for(const key of edge.segments){
            if(edge.from===selected||edge.to===selected)related.add(key)
            if(edge.used>0)used.add(key)
            if(edge.disrupted)stopped.add(key)
        }
        for(const s of atlas.lines){
            const [x,y]=project(places[s.a]),[u,v]=project(places[s.b])
            const active=related.has(s.id), road=s.mode==='road'
            const color=layer==='routes'?(stopped.has(s.id)?'#b33a2f':used.has(s.id)?'#08796e':'#776b5280'):
                active?'#a5462b':road?'#6853377d':'#276d7796'
            g.setLineDash(s.mode==='sea'?[5,4]:[])
            if(active)line(x,y,u,v,'#fff2c2dd',4)
            line(x,y,u,v,color,layer==='routes'&&used.has(s.id)?3:active?2.2:road?1.05:1.35)
        }
        g.setLineDash([])
        labels=[];nodes=[];traffic=[]
        const routes=new Map(now.links.map(r=>[r.id,r]))
        for(const item of now.transit){
            if(layer!=='routes'&&layer!=='region')break
            const a=places[item.start],b=places[item.end],wait=places[item.waiting]
            const route=routes.get(item.route)
            if(!route||(!wait&&(!a||!b||!item.duration||item.segmentTime==null)))continue
            if(layer!=='routes'&&(![route.from,route.to].includes(selected)||item.category==='post'))continue
            const f=wait?0:item.segmentTime/item.duration
            if(f<0||f>1)continue
            const [x,y]=project(wait||{lon:a.lon+(b.lon-a.lon)*f,lat:a.lat+(b.lat-a.lat)*f})
            const color=wait||item.state==='stopped'?'#ab402a':item.category==='post'?'#305c81':'#bb6a13'
            const title=wait?'等待接驳':item.state==='stopped'?'停留中':item.category==='post'?'信使在途':item.category==='order'?'采购往来':'运送在途'
            traffic.push({x,y,site:{id:atlas.regions.find(r=>r.Id===route.to).site,group:route.to,
                label:title+' · '+(wait?wait.label:a.label+' → '+b.label),trip:true},color})
        }
        const hubs=atlas.sites.filter(s=>s.role==='hub')
        const max=Math.max(1,...hubs.map(s=>now.regions[s.group]?.[layer]??0))
        for(const site of atlas.sites.filter(s=>s.role!=='hub')){
            const [x,y]=project(site)
            if(x<0||x>w||y<0||y>h)continue
            dot(x,y,site.id===spot?5:zoom>1.55?2.7:1.7,site.id===spot?'#a23e26':'#f7f0d9','#495e55',.9)
            nodes.push({site,x,y,r:zoom>1.45?8:5})
        }
        const points=hubs.map(site=>{
            const [x,y]=project(site),r=now.regions[site.group]
            const value=r?.[layer],active=site.group===selected
            const radius=value!=null?4.2+10*Math.sqrt(Math.max(0,value)/max):active?7:4.7
            return {site,x,y,r:radius,active,value}
        }).filter(p=>p.x>=0&&p.x<=w&&p.y>=0&&p.y<=h)
        const taken=points.map(p=>[p.x-p.r-2,p.y-p.r-2,p.x+p.r+2,p.y+p.r+2])
        taken.push([0,0,Math.min(356,w-58),85],[w-65,0,w,160],[w-240,h-82,w,h])
        for(const p of points) {
            const {site,x,y,r,active}=p
            if(active){dot(x,y,r+7,'#fff6db7a','#a63e28',1.2);dot(x,y,r+3,'#fff1db')}
            dot(x,y,r,active?'#a43b25':layer==='grain'?'#935919d9':layer==='soil'?'#17667ed9':'#174a42de','#fff7e2',1.8)
            nodes.push({site,x,y,r:Math.max(9,r+3)})
        }
        const intersects=(a,b)=>a[2]>b[0]&&b[2]>a[0]&&a[3]>b[1]&&b[3]>a[1]
        const name=(p,text,small=false)=>{
            const {site,x,y,r,active}=p
            if(small&&site.role==='sea')return
            const size=small?11:active?15:w<580?12:14
            g.font=(small?'500 ':'bold ')+size+'px "Noto Serif CJK SC","SimSun",serif'
            const tw=g.measureText(text).width+10,th=size+7
            let box=null
            for(const offset of [r+4,r+17,r+34,r+51,r+75]) {
                for(const [dx,dy] of [[1,0],[-1,0],[0,-1],[0,1],[1,-1],[-1,1],[-1,-1],[1,1]]) {
                    const a=x+(offset+tw/2)*dx-tw/2,b=y+(offset+th/2)*dy-th/2
                    const next=[a,b,a+tw,b+th]
                    if(a<4||b<3||a+tw>w-4||b+th>h-7||taken.some(item=>intersects(item,next)))continue
                    box=next;break
                }
                if(box||small)break
            }
            if(!box)return
            taken.push(box)
            const [a,b]=box
            labels.push({site,box})
            const tx=clamp(x,a,a+tw),ty=clamp(y,b,b+th)
            if(Math.hypot(tx-x,ty-y)>r+6)line(x,y,tx,ty,active?'#a5432b':'#43554abd',.9)
            if(active) {
                g.fillStyle='#9e3926';g.beginPath();g.roundRect(a,b,tw,th,4);g.fill()
            }
            g.textAlign='center';g.textBaseline='middle'
            if(!active){g.lineWidth=3.5;g.strokeStyle='#faf2dbe0';g.strokeText(text,a+tw/2,b+th/2)}
            g.fillStyle=active?'#fffaf0':small?'#3b514a':'#1d3d34'
            g.fillText(text,a+tw/2,b+th/2)
        }
        for(const p of points.sort((a,b)=>Number(b.active)-Number(a.active))) {
            name(p,p.site.label+(p.value==null?'':' '+fmt(p.value)))
        }
        if(zoom>1.7)for(const p of nodes)if(p.site.role!=='hub')name(p,p.site.label,true)
        for(const {x,y,color} of traffic){
            g.save();g.translate(x,y);g.rotate(Math.PI/4)
            g.fillStyle=color;g.strokeStyle='#fff6df';g.lineWidth=1.6
            g.fillRect(-4,-4,8,8);g.strokeRect(-4,-4,8,8)
            g.restore()
        }
        if(w>740) {
            g.save();g.translate(44,h-87);g.fillStyle='#384c40';g.textAlign='center';g.font='bold 13px Georgia'
            g.fillText('N',0,-26);g.beginPath();g.moveTo(0,-16);g.lineTo(7,8);g.lineTo(0,3);g.lineTo(-7,8);g.closePath();g.fill();g.restore()
        }
        if(focus)showTip(focus)
    }
    function pick(x,y) {
        const marker=traffic.find(p=>Math.hypot(p.x-x,p.y-y)<7)
        if(marker)return marker.site
        const tag=labels.find(o=>x>=o.box[0]&&y>=o.box[1]&&x<=o.box[2]&&y<=o.box[3])
        if(tag)return tag.site
        return nodes.filter(n=>Math.hypot(n.x-x,n.y-y)<n.r).sort((a,b)=>Math.hypot(a.x-x,a.y-y)-Math.hypot(b.x-x,b.y-y))[0]?.site
    }
    function showTip(pos) {
        const {x,y}=pos,site=pick(x,y)
        tip.hidden=!site
        c.style.cursor=drag?'grabbing':site?'pointer':'grab'
        if(!site)return
        const r=now.regions[site.group]
        tip.textContent=site.trip?site.label+'\n按路段实际进度定位，点选查看本段去向':site.label+'　'+(site.role==='hub'?'地区接入点':site.role==='sea'?'海路参考点':'参考地点')+
            (r?'\n所属地区人口 '+fmt(r.people)+'　粮 '+fmt(r.grain):'\n没有独立地区账户')
        tip.style.left=clamp(x+14,4,w-tip.offsetWidth-6)+'px'
        tip.style.top=clamp(y+13,3,h-tip.offsetHeight-5)+'px'
    }
    function position(e) {const rect=c.getBoundingClientRect();return {x:e.clientX-rect.left,y:e.clientY-rect.top}}
    function scaleBy(f,x=w/2,y=h/2) {
        const px=lon+(x-w/2)/sx,py=lat-(y-h/2)/sy
        zoom=clamp(zoom*f,.85,7);updateScale()
        lon=px-(x-w/2)/sx;lat=py+(y-h/2)/sy;draw()
    }
    c.addEventListener('wheel',e=>{e.preventDefault();const p=position(e);scaleBy(Math.exp(-e.deltaY*.0013),p.x,p.y)},{passive:false})
    c.onpointerdown=e=>{c.setPointerCapture(e.pointerId);drag={...position(e),lon,lat};tip.hidden=true;focus=null}
    c.onpointermove=e=>{
        const p=position(e)
        if(!drag){focus=p;showTip(p);return}
        lon=drag.lon-(p.x-drag.x)/sx;lat=drag.lat+(p.y-drag.y)/sy;draw()
    }
    c.onpointerup=e=>{
        const p=position(e)
        if(drag&&Math.hypot(p.x-drag.x,p.y-drag.y)<5){
            const site=pick(p.x,p.y)
            if(site)choose(site.group,site.id,false,site.trip?'trade':null)
        }
        drag=null;focus=null;tip.hidden=true
    }
    c.onpointercancel=()=>{drag=null}
    c.onpointerleave=()=>{tip.hidden=true;focus=null}
    $('plus').onclick=()=>scaleBy(1.38)
    $('minus').onclick=()=>scaleBy(1/1.38)
    $('fit').onclick=()=>{zoom=1;lon=115.3;lat=32.3;draw()}
    new ResizeObserver(resize).observe(c)
    resize()
    return {
        setAtlas(data){atlas=data;places=Object.fromEntries(data.sites.map(s=>[s.id,s]))},
        update(data,id,site,mode,center=false){
            now=data;selected=id;spot=site;layer=mode
            if(center&&places[site]){lon=places[site].lon;lat=places[site].lat}
            draw()
        }
    }
}
