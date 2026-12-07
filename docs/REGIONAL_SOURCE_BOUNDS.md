# 区域原料与地方办理：来源边界

基线 `92fb449a49a9f140a41d266380af30260f1f9d67`；Issue #9。
本目录版本为 `opening-evidence/3`。以下是可检查的机制参照，不是地区产量或地方执行率。

| 来源 ID | 实际材料与适用边界 | 本批用途 | 不能证明 |
|---|---|---|---|
| `naifu_cotton_process` | [《乃服·布衣、赶、弹、纺》](https://www.shidianguji.com/book/7246308978584453155/chapter/1JAUW6SYNXD8B_45)，松江织造、芜湖浆染分别记述 | 原棉的去籽、纺织链；不是麻类链 | 不能因古名含“麻”就把原棉等同于苎或蕉 |
| `naifu_ramie_process` | [《乃服·夏服》](https://www.shidianguji.com/book/7246308978584453155/chapter/1j4h97mzjpags_46)，苎段没有县区产额 | 苎的采剥、干燥、受限浸析及纺织顺序 | 概述不构成全国种植许可；水工、收期、产率均未定标 |
| `naifu_fujian_banana_fiber` | 同上，闽中蕉皮纤维 | 材料识别的反例 | 不是苎或棉；该段不能给本批成衣配方背书 |
| `minshu_fujian_bast_textiles` | [《闽书》卷150南产志·麻](https://www.shidianguji.com/book/NA02515/chapter/1m5rkrciqbr4q)，明何乔远，明确闽中夏布材料，古名有混称 | `southeast` 内“福建材料样区”的地方材料参照 | 不能锁现代植物分类、逐年田额、初储或商品量；不铺满整个浙闽聚合区 |
| `ming_huidian_registers` | [《大明会典》卷20](https://www.shidianguji.com/book/CADAL02088024/chapter/1lddg8fcon7y8)，册式、推收过割与逐级核算规范 | 区分实际变化、所登记录与复核结果 | 不证明1627–1644某县实际执行，不授权折银、缓征，也不提供执行成本/容量 |
| `chen_jiru_seasonal_credit` | [陈继儒尺牍馆方释文](https://digitalarchive.npm.gov.tw/opendata/Pub/Detail/19929?dep=P&mode=full)，江南语境、确县确年未定 | 地方季借工本的机制参照；实际出贷仍需已收资源与自愿选择 | 建议不是已出借；无全国利率、借额、受益率 |

## 程序与真实事实分开

- 苎材料采用 `BastFiber`，原棉为独立 `Fiber`。本批没有新增跨区麻料市场。
- 根选择的福建样区上限 `6/224`、初储 `4`，以及起作月、收获月、棚架、水量和工时，全部是合成情景参数。其他地区未启用是缺校准的场景选择，不是历史产量为零。
- `bast_species=synthetic_ramie_reference` 只是本批工艺模型身份。未启用显式外推时，来源必须是福建样区的 `minshu_fujian_bast_textiles`，处理链为 `naifu_ramie_process`。
- 明制登记参照仅用于选定的松江、南京合成办理试区。`dues_register_first_year/last_year=1627/1644` 是模型窗口，具体地方施行年仍未知。明法理不等于明实占，二者都不能替代实际有权官署、经费和持证经办工时。
- 土地转移、应征基数、旧欠、出贷、实收仍由各持权域与唯一 World 提交；本目录不生成这些事实。

## 查询与可验证限制

`OpeningEvidence.Query(opening, region, year, "fiber"|"fiscal"|"office")` 是运行期可调用的开发核据接口，支持1627–1644。
默认不传域时仍返回原六域，避免改变已有查询口径；新增域必须显式请求。

`BastCropAllowed`、`DuesRegisterApplicable` 和 `RegisterBasis` 可约束配置或规范来源的适用；它们不授予物理资源或制度执行权。
本批冻结配置写入 `Opening.Evidence`，改了原料身份、地区或资格却未显式重建开局，会被拒绝。

历史缺值不生成数值键，状态为 `unknown`。查询年不冒充另一个年份的开局，实际控制列只标所选开局。
1637技术书用于更早开局时明确标为机制外推，目录不会进入角色的 `Known`。
版本1目录与当前版本不隐式互换；继续存档须按实际规则和内容指纹验证，不向旧档回填新作物、债务或权利。

## 可配置输入与普通世界危机

`Opening.Evidence` 是同一开局内的权威目录；只读 SQLite 由此目录派生，不反向写世界。
稳定键为 `source/<id>`、`alias/<id>`、`binding/<region>/<domain>`、`input/<template-key>`、`parameter/<rule>/<key>`、`input_gap/<hazard>`、`responsibility/<20-class-id>`。
每行保留 `kind/version/evidence_class/region_scope/time_scope/calendar/unit/quality_level/locator`；Refs 是规范化的原来源 ID。
`input/` 另有精确起止年月、`input_version`、定义摘要与原申明引用；缺来源、坏引用、越地、越窗、错单位、合成强度冒充史值及冻后改定义均拒绝。
`parameter/aggregate_opening` 明确未校准的线路、政体、私户、流域和开局账户；不存在原始史料数字的伪引用。
20类责任是逐项状态，默认沿基线标为部分或未接通，不能据此宣布全世界第一关通过。

- `HistoryCrisis` 读取此前已结环境、真实账户、迁徙累计与公开已完成恢复事实，形成 watch/crisis/persistent/recovering/recovered；不会扣粮、移人、改控制或替官署完成恢复。
- `HistoryEnabled=false` 关闭日历历史压力，普通世界的这条实际危机观察仍运行；`Parameters["history_crisis"].Numbers["monitor_enabled"]=0` 可独立切断观察线。
- `regional_crisis_assessment` / `regional_recovery_assessment` 经 World 的聚合统计池有正时滞送达。本地、上级、邻区分别取得有限字段；邻区没有当地全账、私银或未来事件。
- 阈值和周期全部是合成规则参数，实际危机/恢复是运行派生事实，引用已结状态与规则版本，不强加史书因果。
- 当前江淮历史压力仅减少 `huai_lower` 的未来新补给；有水土缓冲时可以没有作物或出口差异。不能以预设饥荒或加系数制造结局。

## 揭阳有限设施输入与未核灾种

`jieyang_1641_earthquake` 据[漳州史志网《地震》](https://zz.fjdsfzw.org.cn/2017-06-06/content_90701.html)二“邻区辐射及本区强震”第（五），记录1641-11-26广东揭阳东。它是二手重建，原震志未核；该页对诏安等波及另列，不能外推整个岭南。网页震级、烈度、深度作为来源文字，不直接换算损伤率。

`jieyang.1641.infrastructure.v1` 将该公历月明确对齐模型1641年11月。十月提出只在十一月有效的 `infrastructure_shock_bp`；同一 source/region 实际受理后不重复。局部样区份额1000bp、易损5000bp、合成有效暴露500bp分别列明，均不是历史量；作用仅限 `lingnan` 账户中已声明的有限设施资产，无资产不造损坏，也不直接写伤亡。十一月新开局若无预装物理窗不能倒填已执行灾害。

史料不足的洪涝、寒冻、风暴等保留有类型的 `input_gap/`，不以未知为零；`History.SyntheticPressure` 可显式建立有限物理机制对照，不冒称历史事件。新增真实条目仅填其特定时地，其他地区和强度仍未知。

本批复验：隔离编译使用集成树 `e5f0568` 的开局入口与本组文件；来源查询四组/342地年、历史九组通过。正式 Game.Open 以无剧本 seed1推进180日，19区均被评价，实际产生260个延迟观察；单关监测对照0个，存读摘要一致。此结果验证信息链，不等于新自然物理通道已完成整树验收。


单输入控制：`WorldOptions.Parameters["history_input/" + templateId].Numbers["enabled"]=0` 只断该模板，原来源目录与其余事件保持。唯一允许值为0/1、唯一字段为enabled；未知ID/字段/值拒绝。`History.ValidateOptions` 可供共同开局/恢复入口作D0校验，Plan也独立执行。Options随正式存档序列化并进入身份，目录的 `parameter/history_input/<id>/enabled` 仅记录默认值1和模型开关性质，不把关停选择伪作史料。


## 本批固定物理复验

对固定集成 `ad0cb1b4cb2e9709e96ea67636bfcd37cd729abd`，保持其余历史输入不变，仅以已保存的开关关闭 `jianghuai.drought.v1` 作对照。三种子0、1、29、各三种公开profile至D390：

| 种子 | 新补给关旱/开旱 | 普通与原有限出水收成 | 新浅蓄profile作物实用水 | 新浅蓄profile收成 |
|---|---|---|---|---|
| 0 | 372/309 | 1037/1037 | 214/207 | 1037/1004 |
| 1 | 371/308 | 1037/1037 | 214/204 | 1037/992 |
| 29 | 375/312 | 1037/1037 | 214/208 | 1037/1005 |

每组完整13期真实水账校验含加工用水，少补给63不是直接扣土水、库存粮或人口。浅蓄边界由内容owner明确标为合成；2500bp保持不变。已结江淮出口无差异，不能把减产自动叫作异地贸易断流。完整 `HistoryChecks` 十组及aggregate-world组通过，另含实结贸易/回款、观察未到不可见、D181存读和1640旧档进入1644与1644/12新档分离。实际执行184.858秒，临时独立产物位于 `/tmp/mingmo-history-ad0.y5q4bi3u`，不作为分发路径。

固定 `9fe06d7` 揭阳预验：模型m22提出，m23有限设施24中实损1，m24本地才收group_pressure。观察号 `stat/23/region%3Alingnan/region%3Alingnan/group_pressure/group-pressure%2Flingnan%2F23`，没有自动进入明廷视角；D690存读再到D720摘要一致。至m36仍唯一一次受理、损1未修，36期完整水等式成立。最终再锁版时需以相同规则指纹复验，此预验不冒充最终库接收签字。

DATA01来源/输入目录、DATA02有限历史输入及运行派生危机、DATA03派生只读研究入口沿同一C#权威；SQLite由集成代产，地区时窗、等级、别名、未知值与外键需由本线真实回读接收。两个日期只作复盘，不替代先设计、再安排范围与排期；当前条目或测试不等于全世界第一关通过。

## DATA 工艺见闻：固定原账与逐期状态证据

独立工具 `tools/verify_craft_observations.py` 先核固定源码提交与所有Core源文件摘要，再对同版二进制运行。临时C#观察器仅调用公共Game/World接口，记录真实月结 `craft_practice/iron_skill` 前后值、原库存与实产/实耗/工时；最终用正式CLI读取同一存档的完整 `--audit` 并核状态摘要。学习时间来自这些实际状态差分，不能从见闻收报推成掌握，也不能从终局audit倒造逐期技能。报告是研究证据，不额外授予角色可知范围。

基线 `700c87952428d14a7afbb5f4fed356ba4b37f63d` / Core `41f5db01…`，1640普通开局，关闭历史剧本，0/7/29三个种子各24个月：全部19区逐期核验；每组13个开局无冶铁技能的地区实际获得技能，11区在窗口内首次产铁。只在隔离副本用既有 `WithholdStatistic` 截住已经pending的 `craft_report`，每组47份被截、零份到达；这13区无新练习、无新掌握、无新产铁，原始有技能地区仍产铁。未改生产或政体规则。

| seed0实绩 | 实际时序 | 限制或反例 |
|---|---|---|
| 西南→岭南 | 西南M5实产铁后发见闻；岭南M6收到；M7练习0→1，M8练习1→2且技能0→1；M13首次实产铁 | M8期初矿0、木1，木1用于练习，仍未产铁；不能把M6收报标作已学会 |
| 四川 | M7/M8两次实际练习，M8获得技能，M13首铁 | 学会与实际有料生产相隔5期 |
| 江淮 | M9/M11实际练习，M11技能转变且首次产铁 | 练习并非强定连续两月 |
| 松江、东南 | 均M12/M13练习；松江M14、东南M16首铁 | 地区所知相近，真实首次采用仍可不同 |
| 朝鲜、后金 | 均M16/M17练习，M17技能转变 | 截至M24无产铁，未称永远不能生产 |

普通组各148份见闻中143已达、5仍pending。西南→岭南的M5报告在M5回看不可见、M6岭南可见，中原不能读该回执。工具逐笔核来源当期确有实产；逐期核产铁实扣矿、练习/产铁/公发用木分账、工时与库存恒等式，不用转发次数代替训练事实。旧WorldTrajectory的received白名单漏craft_report，原始SignalPools并未漏；后续投影修复必须另标版本，不能倒称旧投影已有这些记录。

**义务与供应凭据。** 同组江淮M1报表于M2到明，M3形成已实资3粮/3银的三期服务；M4/5/6各实际履工1，末期未实续供，M6形成中止统计、M7明才收到。来源、实际出资、已履工、续供承诺、未续回报分别有记录。该项供应地有实际银入账，但本项批次受益不构成独立供方议价/同意的证据，也不能将未续额自动叫作法律债务或推断其动机。工具只列原有账与可知回执，不创设制度。

**史料适用。** 现有 `naifu_cotton_process/naifu_ramie_process` 证明的是棉/苎工艺顺序与有限地方参照，不是本模型冶铁学习制度的出处；两次练习、木工消耗、技能初分、学习窗口均为合成。陈继儒季借材料不能推出师徒、行会、训练许可或无条件融资；跨辖支供仍须遵守上一节已明示的史据边界，具体冶铁教学时地待补。

已跑入口（`--expected-commit` 是Git提交，`--expected-rules` 是Core源摘要）：

```sh
python -B tools/verify_craft_observations.py --source-root <固定源码树> --expected-commit 700c87952428d14a7afbb5f4fed356ba4b37f63d --expected-rules 41f5db01c23afd464db18704014e6e77a000d1765dca0f4adbef1253396f6478 --cli <同版CLI>/MingMo.Cli.dll --dotnet <SDK>/dotnet --months 24 --seeds 0 7 29 --output <私有证据目录>/craft.json
```

基线实绩分别在 `/tmp/mingmo-craft-evidence.bz_odq5t/seed0.json`（69.789秒）和 `/tmp/mingmo-craft-more.wneoehnh/seeds7-29.json`（153.431秒），含压缩原始audit与逐期观察，不是发布路径。19区全部保留；未知窗口不补“从未”，初始隐式practice=0仅使用源码明示的新世界默认，后期字段若缺失直接拒绝，不当历史未知为零。

## 新候选Core 4f12d5ea 同版复核与冶作史源边界

复核实际Git提交 `50134d7cb5efe2d6234178d0ac4371ef826a41f3`、Core源摘要 `4f12d5ea8973c9b4d4a90cc437dca541c5237536f2c2f0f596becd90b8af08ad`。先前观察到候选工作树推进，工具在开跑前即拒绝不匹配提交；随后固定独立detached源码与实际已编译CLI/Core副本，不与集成工作树竞写。0/7/29三种子、各24期普通与单断工艺传播共六轨全部通过：每轨19区材料、工时、库存恒等式与正式CLI存档原始audit重放一致；各普通轨13区新增技能、11区窗口内首铁，单断传播均0/0。普通各143已达/5pending，截报各47withheld。该版投影已列craft_report，本工具仍独立读完整原账。只验已有冶铁通道，不代表全工艺系统齐备；沿普通无剧本开局，未启候选征购开关。

| seed0实际月结（模型年月） | 取得技能但未出铁的当期原账 | 判断边界 |
|---|---|---|
| 岭南、四川 M8（1640-08） | 实际practice1→2、skill0→1；期初矿0、木1；练习实用木1，公发木0，候选冶铁前余木0；部门实际工2/源码上限2，全非农可用4，实产医料1、铁0 | 在当前模型原料候选条件下，矿/余木均不满足。工作全部分配是实绩，不单独宣告它是唯一原因 |
| 朝鲜、后金 M17（1641-05） | 实际practice1→2、skill0→1；期初矿1、木1；练习实用木1后余木0；部门实际工2/上限2，全非农可用4，实产牲畜1、铁0 | 不能称这两地当期缺矿；余木不足可定位。未做单项补回试验，不给并存条件排主因；截至M24无铁不等于永久不能生产 |

这些是 `runtime_derived` 同档事实；地区初始资源、部门上限、两次练习及每次木/工数是 `synthetic/model_parameter`。`craft_report.Values.Text.skill` 仅指所闻工艺名，不是学徒技能状态。训练事实的依据是月结真实Nonfarm状态差分，不是现有终局audit中不存在的历史技能字段，更不是新授予角色的可知权限。

**公开技术原文旁证，文档核点IRON-CONTEXT-01，未写冻结来源库。** 已重新回读[《天工开物》五金第十四·铁第1–2段的固定公开转录](https://zh.wikisource.org/w/index.php?title=天工開物/鐵&oldid=460047)，并由[全书目录](https://zh.wikisource.org/wiki/天工開物)核章节及1637初刊参照。证据层级为 `primary` 技术文献的现代转录；文字可重检，未独立校勘纸本图页。首段所列甘肃、泉郡、燕京遵化、平阳等是原文产地线索，不能自动映射成模拟大区的统一矿额。次段记矿料加工、炉体、硬木柴/煤炭/木炭的地方替代及多人协作，能旁证“有技法仍需实际物料与劳动条件”；不能证明各地具体授艺传播、两个月学会、二元技能、现行投入比或工时配额。

尤其不能把本模型的余木不足写成历史上该地必无其他燃料。现冻结content-pack实查20个source条目，尚无直接冶作出处；乃服已有三条是棉/苎/蕉、1637刊本技术参照，不挪作铁业出处。此文档核点补可检原文与估值边界，不追加C#来源记录、初值、核心或政体规则。

完整新核报告 `/tmp/mingmo-craft-4f12-fixed.ogdjqss2/craft-4f12.json`，783831字节，SHA256 `e3a6be9f6e7d3ddde1705b9d2489d902099e7a001014491d311d245732e58b2f`；实际运行255.187秒。紧凑交付摘要为同目录 `summary-4f12.json`，含各地时点/等级/投入、单断对照和可知凭据。封存Core.dll SHA256为 `c0f22bae10de4cb66f2b7c1cb1f471dcecbb4fbc92be63187c9850f91d871d25`，CLI.dll为 `42663a33d9eb4dad451faf8bbb5a4396210fe9e4b9da55f9eb040e8de0f56b0a`。这些为私有实测产物位置，统一交付由集成人留存；历史参数与角色授权没有因本报告而升级。
