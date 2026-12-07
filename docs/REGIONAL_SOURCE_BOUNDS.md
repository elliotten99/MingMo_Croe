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
