# 州府地理与正式世界

[原表及授权范围](20261230/SOURCES.md)　·　[年段证据](periods.csv)　·　[World 查询实现](../../src/MingMo.Geography/WorldAdministration.cs)

## 史料地图数据

`map_data.py` 把已核定的政区表、年段和本地增补包整理为一个 GeoPackage。需要 Python 3.11 以上和 GDAL 的 Python 绑定。只写入仓库外的新文件，输出含私有引文，不得提交或公开。可直接用 QGIS 浏览属性表。

```sh
python3 -B tools/ming_admin/map_data.py "$ADDON_ZIP" "$PRIVATE_DIR/MingAdmin.gpkg"
ogrinfo -ro -so "$PRIVATE_DIR/MingAdmin.gpkg"
```

- `units` 使用原 `unit_id`、汇编上级和卷次，另列核文版本与原书领数。`parent_periods` 按有据年段分列，`late_ming_notes` 保留原表备注。
- `place_text` 记录山川名称、水系短语、条头位置和异名候选。用原库 `units.text[source_start:source_end]` 回查，按 Unicode 字符从零起算，末位不含。方位只记原词。共用正文标 `shared_text`，题名不一致标 `heading_disagrees`。同段可同时出现水名和水系短语，行数不能当作独立地点数。
- `mentions` 按原句和类别收录渡口、道路、驿道、桥、关隘等线索。`candidate_sources` 的 `evidence` 指向含提名依据的原句，`also_indexed` 保留并列出处。`stations` 按来源出现计，分别回指 `station_candidates` 和 `itinerary_nodes`，不按同名合站。
- `itineraries` 和 `itinerary_nodes` 保留卷、篇、原序、转录与年代标记。`reported_distances` 区分原载及分程展开。`reference_pairs` 和 `unlocated_pairs` 只记来源相邻与缺证情况。
- 仅 `modern_reference` 有几何，为 WGS84 今地参考。其余均为无几何属性表，不从今地点生成治所、站址、边界、道路或河线。`provenance` 列出两张事实表与增补包的摘要。

## 正式世界的地点与账户

正式连续世界（`daily-world-v5`）从 [Core 地点索引](../../src/MingMo.Core/Spatial/AdministrativeIndex.cs)读取 2,008 个稳定 ID、汇编上级、分年推定上级和 94 个图册文字对应。`AdministrativeIndex.Find(id)` 接受原始单位 ID。`SourceParent` 保留汇编关系，`ParentIn(year)` 在没有该年推定时返回空串。索引由 `python -B tools/ming_admin/runtime.py --write` 从批准的事实表、年段和图册检索词生成，不含今地坐标。纯 Core 宿主无需加载查询程序集或外部表。

`Game.OpenWorld` 与 `Game.OpenNew(options, Game.WorldBaseline)` 在开局副本中解析 `BlockedRoutes` 和 `v5/debt/*` 的 `from`、`to`、`route`。可以继续使用原地区键，或在下表年段用 `admin/` 加单位 ID。只有直接对应已有地区账户的四府可用。上级、子单位、经过站和聚合地区枢纽均不继承账户。

| 府 | 输入 | 地区键 | 可解析的公历年 |
|---|---|---|---|
| 顺天 | `admin/mingshi.dili.40.0001` | `shuntian` | 1627–1643 |
| 苏州 | `admin/mingshi.dili.40.0240` | `suzhou` | 1627–1643 |
| 松江 | `admin/mingshi.dili.40.0249` | `songjiang` | 1627–1643 |
| 西安 | `admin/mingshi.dili.42.0694` | `xian` | 1627–1642 |

`opening.ServiceAddress(address)` 分开返回原地区、图册接入点、开局府和站点文字对应。`World.ReadMapRoute` 按当前秒的公历年解析两端，随后沿原有服务查封闭、停用图段和线路限额。报价不预留运力。开局已指认的债务和封路保存原地区键，年段届满后仍按原票履行。新请求缺少年段时拒绝使用该府 ID，原地区键继续有效。

`World` 开局核对地区、持户和服务链。发运、逐日推进和恢复时按持户的账户所在地核对有向行程。交易和维修采购发货时还核对回款路径，不预授返程运力。同地交接可无行程，仍须等交割。地图和地点史中的 `administrative_mention`、`nominal_parent`、`prefecture` 分别表示文字对应、当时推定上级和有据的府账户。地图 `route/freight/*` 以 `origin_`、`destination_` 分列持户、地区、接入点及发运时有据的府。人口、财产、所有权与在途负担沿用原账。

## 查询

从仓库根目录构建 Release CLI。命令中的 0 是自开局起的第 0 秒。载档回看时，指定的秒须已到达。

```sh
dotnet build -c Release src/MingMo.Cli
cli=src/MingMo.Cli/bin/Release/net8.0/MingMo.Cli.dll
dotnet "$cli" --whole --start-year 1627 --region-route admin/mingshi.dili.40.0240 admin/mingshi.dili.40.0249
dotnet "$cli" --whole --start-year 1627 --admin 0 苏州府
dotnet "$cli" --whole --start-year 1627 --admin-transport 苏州府
dotnet "$cli" --whole --start-year 1627 --admin-transport 南京/揚州府/通州
dotnet "$cli" --whole --start-year 1627 --admin 0 children:南京/蘇州府
dotnet "$cli" --whole --start-year 1627 --admin 0 parent:河源
dotnet "$cli" --whole --start-year 1627 --admin 0 effective-parent:河源
dotnet "$cli" --whole --start-year 1635 --admin 0 effective-parent:河源
dotnet "$cli" --whole --start-year 1644 --admin 0 status:inferred
```

纯 C# 调用方引用 [MingMo.Geography](../../src/MingMo.Geography/MingMo.Geography.csproj) 和原有 Core，导入 `MingMo.Core.Spatial`。由 `Game.OpenWorld` 或 `Game.Restore` 获得同一 `World` 实例后调用以下扩展方法。

| 入口 | 含义 |
|---|---|
| `world.ReadAdministrativeMap()` / `--map` | 在原有地图副本上增加当前时点的行政索引 |
| `world.ReadAdministrativeHistory(asOf, names)` / `--place-history 秒` | 对照指定秒的原始地点史、法统、实控和征收期。可选的 `PlaceNames` 用于观察者地名注释 |
| `world.ReadAdministrativeTransport(query, names)` / `--admin-transport 查询式` | 按当前秒查询文字对应的图册点、相邻图段与有向行程。支持同一套行政查询式 |
| `world.ReadAdministration(asOf, query, names)` / `--admin 秒 查询式` | 返回筛选命中的单位和 `administration` 表头。表头的状态计数针对全表，`matches` 才是本次命中数 |

原 `World.ReadWorldMap` 和 `ReadPlaceHistory` 仍可独立调用。这些扩展方法只接受正式连续时钟，使用该世界的历法和已到达的时点，不要求调用者另传开局年份。地图点和结算区的 `Refs` 追加 `admin/` 键，使用前按前缀筛选。原来的 `site/`、`region/`、`term/` 引用保持原义。观察不开放人物知识，不提交世界事实，不增账户、道路、运力或控制权。跨版读档仍执行原生配置与状态校验，行政数据的三个摘要另列在查询表头。

- `mingshi.dili.40.0240`、`admin/mingshi.dili.40.0240`、`南京/蘇州府` 均定位同一单位。路径使用原表字形。重名不去重，例如 `通州` 对应京师和南京两条路径。裸名合并原表名、地点现名和曾用名。四个重点府可用正式区名苏州府、松江府、西安府、顺天府。没有全表繁简转换。
- `site/tongzhou` 借原站点的顺天分组消歧。`region/suzhou` 返回整个工程组中有文本关联的单位。区域与行政隶属独立，例如耀州可关联西北边区站点，原书路径仍在西安府下。裸区域名“两广”不指广州府。
- `level:府`、`level:直隶州`、`level:属州`、`level:县`、`level:特殊建制`、`level:省级` 按汇编类型筛选。15 个根连接两京十三司。另有 162 府、28 直隶州、232 属州、1,173 县和 398 项特殊建制，包括 6 个上级为特殊建制的属州。
- `parent:` 与 `children:` 查询汇编的直接关系，对应单位的 `Text.source_parent` 与 `Refs`。`effective-parent:` 和 `effective-children:` 只循 `Text.effective_parent`。四种关系操作都要求输入唯一。工程区 `region/` 只能反查文字关联，不能作为父子关系的主体。遇同名请用原路径或 ID。有效上级改变时 `Text.path` 仍是来源索引。没有可用关系时返回空集合。
- `status:` 可取 `derived_root`（派生根）、`inferred`（在该年可采用的名义隶属推定）、`historical_only`（仅历史参考）、`pending`（待核）。未收录、期限外和证据冲突均不填当期上级。无命中不证明历史上不存在。

## 州府与图册交通

`--admin-transport` 从同一个连续世界读取当前行政查询和图册。载档或推进后以 `transport.Numbers.as_of` 为准，不把当前封航状态回填到往日。行政层保留出处、名义上级证据和今地参考点各自的标记。`transport` 标注图册摘要、当前计时方式和合成性质，参见[图册来源](../atlas/sources.json)。

| 返回键 | 读法 |
|---|---|
| `admin/单位ID` | 仅沿已审定的 `atlas_site` 文字对应查图。派生根和特殊建制不按名称挂点。没有对应时保留行政行，交通为空 |
| `site/点ID` | `Refs` 列出该点的相邻图段。不同方式可共用起迄点，须保留段 ID |
| `segment/段ID` | `a`、`b` 为图册点 ID。保留双向方式、模型长度与当秒封航标志。`Refs` 仅列本次命中的有向行程 |
| `edge/有向行程ID` | `Refs` 为从起点到终点的全部图段，顺序与原图册一致。完整行程可包含所查地点之外的段。`quote_eligible` 按当秒停运和该方向发运地的线路限额判断能否参加路线报价，不承诺订位 |
| `visit/edge/有向行程ID/序位` | 序位从 0 开始，区分起点、过境和终点。`incoming`、`outgoing` 分别指前后图段，端点一侧留空 |

例如查苏州府可见 6 个相邻段，其中 2 个为支线。苏州至无锡的运河与公路各自保留。查吴江可见 4 个相邻支线段，经过这里的既有有向服务为 0。查通州保留京师与南京两条行政记录，仅顺天府一条有既有图册对应。缺少图册对应不能证明历史断路。图册中的经过记录不证明古站位置、驿程、通行权或可订运力。

## 私有历史交通查询

可选的 `--transport-evidence` 读取独立资料索引。原包、解压目录、索引及查询结果均留在仓库外。常规开局、图册和存读不依赖这些文件。以下命令沿用上文的 `cli` 变量，`private` 指向本机私有目录。生成索引需要 Python 3.10 或更高版本，输出须为新文件。

```sh
index="$private/transport-v1.tsv"
python -B tools/ming_admin/transport.py "$private/MingMo_Transport_Addon_20270101.zip" "$index"
dotnet "$cli" --whole --start-year 1627 --transport-evidence "$index" label:新店
dotnet "$cli" --whole --start-year 1627 --transport-evidence "$index" yitong.v05.r12.gap.8
dotnet "$cli" --whole --start-year 1627 --transport-evidence "$index" admin/mingshi.dili.40.0240
python -B tools/ming_admin/check_transport.py "$cli" "$index"
```

生成器固定原包字节数与摘要，只读所需表，核对路线内部连续序位、邻接两端和缺口覆盖。索引不含几何、原文整段、坐标或运行路网。C# 使用 `HistoricalTransport.Load(path)` 核对索引摘要，随后调用 `world.ReadTransportEvidence(index, query)`。表头 `transport_evidence.Refs` 列出直接命中，其余行提供上下文。载档按当前秒读行政年段，原书日期独立保留。此查询搭配 `--save` 只允许新文件。观察结果和索引不会进入存档。

- 行程 ID 返回原序节点、参考关系、缺口及里数记录。239 条行程中有 2 条无节点。5,704 个节点对应 5,467 个同路相邻对，其中 89 对附有今地参考连线标记，5,378 对保留缺口原因。参考行键采用路线 ID 和左端序位组合的 `.ref.` 派生键。相邻只表示编次，不能据此推断道路、可通行方向或崇祯年间的存废。
- 节点、缺口、里数和站点出现可直接按记录 ID 查询。`label:` 仅作原标签精确检索。不同卷、不同路线及同路重名均保留各自 ID。220 条里数中 17 条跨节点，按原起讫保留。`reading=ocr_numeral_review` 提示数字字形待核，其余仍属未核转录。
- `admin/单位ID` 只查表中已有的明确单位引用。站点候选与行程中的站点出现分别保留来源。`reported_location_status` 沿用补充包的标注。坐标只能从原行政层已保留的今地参考点获取。2,906 条出现中确证站址为 0。此层不生成图册边、运行时长或运力。

## 证据与时间边界

`periods.csv` 每行记录单位、该段上级、状态、首尾公历年、版本、定位及理由。首尾年均包含。主证使用[固定版地理志卷四十至四十六](../atlas/volumes.csv)的沿革和编次。依据中提及的兵事另见《明史》[卷二十三](https://zh.wikisource.org/w/index.php?oldid=14172317)、[卷二十四](https://zh.wikisource.org/w/index.php?oldid=14172340)和[卷三百九](https://zh.wikisource.org/w/index.php?oldid=14172507)。兵事只用来收窄可推定年段，不能据此写入演化中的政权或实际征收人。个别属地兵事只提示局部风险，不能自动改变上级名义隶属，也不能据此认定全境受控。编次推定没有逐年独证。推定截止年也不表示建制当年撤销。

按 `ReadWorldTime` 的公历日和完整日差回推查询日期。1627 至 1643 各开局从 1 月 1 日起，1644 从 12 月 1 日起。对年内新置、改隶、复置等事件，缺少精确公历日期时保守排除变更年和次年。共 133 个单位有可用年段，覆盖两京府州、西安府六州、十三司代表，共 1,711 个单位年。当前各开局中 1627 年采用 126 条，1640 年 79 条，1644 年 12 月暂无可用年段。后者及以后不沿用前期推定。

- 河源、和平在 1632 年及以前隶惠州府，1633、1634 年留空，1635 至 1643 年推定隶连平州。永平府及滦州有两段分开的区间。
- 永宁宣抚司天启三年已废。九姓长官司按明确改隶记录另接泸州，太平长官司不自动跟随。
- 云州 `mingshi.dili.46.1784` 在汇编中列直隶州，卷四十六顺宁府及云州条提示改隶。待补核原始层级和沿革。现有 28 个直隶州均可按来源查，27 个有年段。

[图册地点](../atlas/sites.csv)的卷次和检索词可直接对上同卷唯一名称，另有六个卷四十方位词条及顺天通州的明确对照。共关联 94 个地点、15 个工程区，未关联的区也保留结算。图册文本指向与今地坐标互不推导。805 条今地关联共用 745 个来源记录，按原值保留 WGS84 经纬度字符串、记录 ID、来源、许可和今地置信度。未匹配、歧义、搁置 OSM、派生根都没有坐标。176 条治所待核标志中包括 16 条今地高置信，复核标志为 0 也不证明古治所。严禁据今地换算驿程或填补边界。

## 月结和交割

新开连续世界按实际开局初始化。底层地区与各持户的键、权利和存量分开保存。计算分组只组织关账。名义上级、实控、征收、市场联系、订运服务分别取证。图册附加连线不给订运权。不能由今地或汇编行数推算人口、物资、行程或边界。

```sh
dotnet "$cli" --whole --start-year 1627 --districts
dotnet "$cli" --whole --start-year 1627 --day 30 --district-close 1
```

- [World.ReadDistricts](../../src/MingMo.Core/World.DistrictClose.cs) 返回当前执行表。看 `region/<id>` 的 `group`、`previous_group`、`candidate`、`next_reason` 及最近一次复核。`settlement/<中心地区id>` 按中心命名。成员版号仅对规则版本和有序成员映射取摘要。恢复同样的映射可能复用版号，定位历史须同时用批次和月份。
- `World.ReadDistrictCustody()` 挂接非地区持户、资产、地块、债租、授权、服务和未交割票据。索引引用不产生余额或处分权限。持有者、发出地和所在地保留各自的身份。域内日终与当前秒可有差异，实物抵达后仍可能等待交割。
- `--districts` 调用 `world.ReadSettlementMap()`，在权属查询副本上列入有图册文本对应的行政单位。地图的地区行另给 `settlement_group`，地图表头给 `settlement_version`。旧时点地点史不会套用今天的分组。查询只向观察者开放，人物仍按实际送达与有效期限获知消息。
- `--district-close MONTH` 调用 `World.ReadDistrictClose(month)`，限已提交的业务月。新开第 30 日 P2 首次生成。表头给本期批次、版号、下期版号，`district_member/` 给当期区域、站点、复核依据和下期分组。未关闭或升级前没有分组回执的月份拒查。

[分组规则](../../src/MingMo.Core/World.Districts.cs)先保护有证据的开局中枢、开局活跃政体驻地、实控已变及达到规模门槛的地区。其他地区只从同控制者和征收人、双向有服务和容量、较慢一侧至多 24 日且未停运的相邻中心中选择。还须有开局市场联系或当期实际交割的贸易、原棉交易或迁徙。每张已交割票在比较中抵 3 日，最多计 6 张，同分按稳定键序。人口 240 或地区银 100 即可按规模单列。这些是模拟参数。人口与财富取地区真实账面，史料没有给这些阈值背书。无合格邻区时单列。

每 30 日 P2 关账后复核，通常连续两次同向才在下一期采用。短期往返后需连续三次，持续改变仍可切换。中心和成员互相依赖时须先保证中心独立。服务中断当即影响真实派送，分组确认没有宽限通行的效果。旧票沿自身路线和履行记录继续，查询绕行报价不产生订单。

[World.Clear](../../src/MingMo.Core/World.cs) 按组形成实际持户清单并检查期初可支额，竞争按原有全局次序逐户预留。地区粮、购粮缺口、授权和报价不在组内混用。`district_decision` 给经济计划执行前的持户输入和市场摘要。`district_clearance` 的预留仅指本次清算，包括接纳预留，不含之后另装的路粮及日发粮。`district_close` 中 `closed_*` 仅合计地区本账。

`district_dispatch`、`district_intake` 分别对应本批 `PostedFlows`、`SettledFlows`。按原票 ID 追踪，`sent_day` 是发运日，`arrived_at` 是抵达秒，`posted_second` 是该次实际入账日的日终秒。跨组量只计两端已分组且组别不同的票。实收按交割所在期归组，不重记旧期。注意以下口径。

- 货票 `silver` 保留票面值，交易及维修采购价记在 `escrow_silver`，与货票同向作价款索引。只有 `transported_silver` 计入实运银，回款另按反向票核。赈济银粮单列用途，收到后不能直接当普通库存。
- 迁徙公粮会沿途消耗，核发运看当时装粮，核实收看剩余量，私粮单列。维修包每份木料和铁具各一。服务票载荷不折作到货粮。月结转移表覆盖 `FlowPool`，布匹、代送、服役、海外贸易和运费仍要另查各自的日账。

同档复跑时用同一闭日档恢复两次，只在一侧调用 `world.SetDistrictReview(false, key)`。同键同令幂等，冲突及未结日拒绝。干预从下次复核起算，保留确认窗，旧期不改。开局对照也可在配置参数 `v5/districts` 中设 `enabled=0`。这两种实验都不得改变参与者获知的报价。

## 开局证据与待核事项

[中枢表](centres.csv)列有 18 处京师或留都、省治、驻防和商贸地点。开局按地区枢纽站及开局年取值。1627 年命中 12 处。普通站通州、保定、太仓、扬州、南昌、福州的职能只属于该地点。顺天通州据原站分组及蓟镇分守消歧。苏州的商贸依据见《松窗梦语》卷四，松江见《明史》卷八十两浙盐运分司。材料不提供人口、商额或兵额。修改后用 `python -B tools/ming_admin/centres.py --write` 重建，再去掉 `--write` 核对。

[开局检查](../../tests/MingMo.DistrictChecks/OpeningDistrictChecks.cs)逐年运行普通连续世界和联动世界。两者在 1627、1628–1642、1643、1644 年分别形成 16、17、15、14 个结算组。底层 19 个地区账户仍各自持有资源。西安在 1642 年按省治单列，1643 年另开时归中原组，1644 年按模拟政体驻地单列。史料年段只筛选开局，不会在存档跨年时触发易手。缺角色仍可因驻地、规模或缺少合格邻区单列。判断封路另查双向服务、停用路段及容量。

[《清史稿》卷三](https://zh.wikisource.org/w/index.php?oldid=2589314)记崇德元年夏四月定号大清。1636 年元旦开局仍称后金，1637 年起新开局称清，同一政体标识沿用。1644 年 12 月 1 日开局的明代名义上级和中枢角色均留空。程序分别记录法理、实控和征收，开局默认征收者与控制者相同，实际征收仍待独立核验。

- [《明史》卷二十四](https://zh.wikisource.org/w/index.php?oldid=14172340)记锦州降清、开封决河及京师失陷。须分别核辽东走廊分段控制、中原灾后通行及地方征收。一个枢纽的遭遇无法确定整区状态。
- [《清世祖实录》卷九](https://zh.wikisource.org/w/index.php?oldid=5105726)记定鼎燕京。[《明史》卷三百九](https://zh.wikisource.org/w/index.php?oldid=14172507)记西安建大顺、南京拥立福王、成都陷及张献忠称大西国王。须核陕西边区逐年控制和四川分地实控，不能据南京任命认定南京掌握成都。
- [《弘光实录钞》卷三](https://zh.wikisource.org/w/index.php?oldid=414969)记苏松巡抚任免。两府开局日的直接上级、实际经办机构和税粮去向仍须分别取证。原地区余额、市场联系和服务参数均按模拟口径使用。

## 周期负载对照

[周期检查](../../tests/MingMo.DistrictChecks/PeriodicChecks.cs)从 1627 年实际路网筛得陕西西北边区的两个可选中心山西和西安。起始均属山西组。每期向一侧提交 6 项合成工作，连续 12 期。先按当期分组计跨组工作，再调用确认规则决定下期归属。每格为跨组项数加换组次数，每项、每次各计一次操作。测试只比较分组确认，不产生运单，也不估算银粮、耗时或真实季节流量。

| 负载 | 冻结开局 | 连续两期确认 | 当前规则 |
|---|---:|---:|---:|
| 山西先，每两期交替 | 36+0=36 | 60+5=65 | 48+2=50 |
| 西安先，每两期交替 | 36+0=36 | 72+6=78 | 48+2=50 |
| 山西两期后持续转向西安 | 60+0=60 | 12+1=13 | 12+1=13 |
| 西安两期、山西两期后持续转向西安 | 60+0=60 | 36+3=39 | 42+3=45 |

短期往返后，当前规则要求再连续观察三期。两种交替下各换组两次，仍比冻结多 14 次操作。先往返再持续转向时，确认比原两期规则晚一期，多 6 项跨组工作。若需求量不对称且候选始终每两期反转，仍可能长期留在负担更高的一侧。


## 存档升级

原生 `Game.Restore` 仍校验配置、核心身份和完整状态。仅支持从原核心 `ab51d5778072f12eee48df57335d8201c82f50b41b2a2df73abb2d6af5b87a9c` 的正式 V5 连续世界显式导入。旧档与回执应分别留存。命令只创建新目标，拒绝覆盖、改配置、损坏和重复导入。

```sh
dotnet "$cli" --upgrade-geography "$OLD_SAVE" --save "$NEW_SAVE"
dotnet "$cli" --load "$NEW_SAVE" --districts
```

C# 调用 `Game.UpgradeGeography(saved, out options, out receipt)`。先按原始开局、规则和身份核旧摘要，1636 年在旧配置核验中保留旧名。已结期不补造分组。旧档已有月结时，首个新关账期各区先独立，随后按既定窗口复核。未结 P1 校验待扣口粮与旧阶段凭据，重建当前秒并重新签发待执行凭据，P2 历史保留。迁移后用新令牌续行。不能导入时保留原文件，对上述旧核使用 `f4b80e8` 构建继续。更早格式、非 V5、改规则或自定义开局须使用各自原构建。

## 复跑

```sh
python -B tools/ming_admin/check.py
python -B tools/ming_admin/runtime.py
python -B -m unittest discover -s tests -p test_ming_admin.py
dotnet run -c Release --project tests/MingMo.GeographyChecks
python -B tools/core_check.py core
```

构建时嵌入两份批准的 CSV 和年段表，运行时无需 Python、数据库、网络或当前目录。输入限定 UTF-8 无引号平表，换行归一为 LF 后对两表核 SHA-256。导入使用原始 ID，禁止依行号重编。来源更新须复核版本、同名、期间、父链和例外关联。

当前跨版验收以 `f4b80e8` 的 CLI 和本版 Release CLI 为输入。第三个实参为仓库外尚未存在的目录，包含本机存档和核验结果。

```sh
dotnet run -c Release --project tests/MingMo.DistrictChecks
python -B tools/ming_admin/upgrade/run.py "$OLD_CLI" "$NEW_CLI" "$PRIVATE_OUTPUT"
```

下列命令只复现地理查询阶段同核直读结果，候选固定为 `f4b80e8`，不适用于区划核心。先在独立目录构建固定基线 `af58744defab4fd5b13ac0c7d766e20bb3945960` 与候选 Release CLI。指定 `BASE_CLI`、`NEW_CLI` 为两份 DLL 的路径，`CONTROL`、`RESULT` 为仓库外不同的新目录。存档和完整原账留在本机。

```sh
python -B tools/ming_admin/check_saves.py "$BASE_CLI" "$CONTROL"
python -B tools/ming_admin/check_saves.py "$NEW_CLI" "$CONTROL" --check "$RESULT"
```

可在两次运行都加 `--mode plain`、`whole`、`legacy` 或 `years` 选单组。对比原图与地点史时仅移除新增行政行、表头和新增引用，保留其余原字段逐项比较。另核日内秒、年界、实物交割、回款、迁入和完整存档。该组只覆盖指定版本和样本。
