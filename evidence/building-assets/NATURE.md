# 分类资产：自然线实作与实证

基线d63e6c7，独立树construction-nature。自然源提交为5d04fc3与85ed007，仅AssetExposure.cs、EnvironmentRules.cs；核心、经济、公署、开局资料仍各由原owner写。新增测试入口 `AssetExposureChecks.Run()`。所有开局数量、抗损、初始养护、暴露覆盖及工效均为显式合成，不是历史营建普查；单位沿开局声明保存，不把一单元冒作一座实物建筑。

## 计量与单写边界

- 对每个地域×族×真实灾次，只批算冻结Sound、Damaged的有限去向：`damage_units`健转损、`destroy_units`健转毁、`damaged_destroy_units`旧损转毁。健全两去向互斥，旧损转毁不消耗当期新增损；不循环逐座建筑/居民。
- 暴露覆盖与强度分开：`exposure_bp`为该族覆盖比例，`intensity_bp`为真实Modifier.Value或实际洪水量导出的合成比例。强度先受明确抗损、初始养护条件缓冲；全部养护只表初始保护状态，不凭此称已经免费执行了维护工单。
- 整数余数只按seed、真实eventKey、地域、族、去向作稳定批次舍入。零强度、零暴露或足够防护不编损失；揭阳强度未改，不强迫毁掉所有族。测试10000bp强灾使用独立synthetic源，与揭阳无关。
- 自然只发 `asset_exposure` 事实意图：Basis为原件Key/family，Refs必须为原件Key；洪水Basis为flood/month/rid/family，引用当批真实region_environment_settled。World依据同一事件/地域/族的AssetExposures唯一闭账，下一期开批才改资产。
- 每区水工仅一个显式具名代表段组，保留Segment；计数不可与住宅或其他区段相加。只把核心UsableCapacity（water_units_per_period）当本段水路限额，原water_need分母不变。该段覆盖时同源旧通用水损不再产生第二份物理扣损；未启用分类的旧自然语义保留。
- 住宅劳损读取上期真实regional_shelter_balance未安置子集，先扣累计实际流出、死亡增量，再限当前居民及住宅真实容量缺口。经济owner确认机构/亲族入住只有这份逐期整数分配，没有额外隐含人口账；保留一个批次观察滞后，不把新席位/邀请当作已经入住。无核定来源标assessed=0。
- 损工在照护、资格/公私履工已经分配后，从剩余农/非农同池按开局2500bp核一次，不改居民数，不强制迁出。分类住房恢复、实际退出和已安排接纳均可令效果归零，粮仓/公署故障不统一编成同一个情节。

## 实际C#证据

[nature-checks.json](nature-checks.json)保存40个实际核心源文件的SHA、4份测试SHA、编译日志和完整标准输出。编译核心netstandard2.1、保守C#8，测试宿主net8.0，零警告零错误，运行退出0；无联网包源。核心源在本次快照/编译期间全部保持同一SHA。该快照是本线自然文件覆盖核心owner相同路径的真实源码组合，不是stub；旧SourceIdentity常量不当作新候选身份。

1. 纯计量：Sound1000、旧Damaged100，在500bp合成暴露下得到健转损50、健转毁0、旧损转毁5；10000bp独立强灾得到600/400/100。仓储抗损、公共设施零暴露及充分保护均有零损对照。long.MaxValue批量边界不溢出，256个测试种子各自可重复，不是逐实体抽样。
2. 水能：需求20保持20，真实可用段能10时实供10；同案旧震不再另扣。关闭分类后旧震损1、实供19，保留旧口径。未知容量单位被拒。
3. 同池与洪水：80个实际成人工时分为农业49、非农10、住宅损工6、公役10、实付班5；人口不因损工变化。常态排水没有洪灾；实际额外洪水20才产生四族限量意图，分类段不另记通用洪损。
4. 真实World：注册真实环境、经济、政治、公署处理器，历史域仅为明确的有限合成物理输入夹具。M1常态不损；M2只接意图不当期改存量；M3实账住宅950健/50损、水工能力19；同一跨期灾不重复扣。不同新灾M5发意图，M6得到0健/570损/430毁，其中50为旧损转毁；同域未暴露公共设施仍100健。M2带未闭账意图的World.Save/Load到M3完整状态相同。资产毁损不凭空产生死亡/离境。

旧EnvironmentChecks的11组、EnvironmentDynamicsChecks、EnvironmentRecoveryChecks的3组同时通过。这里验证自然、核心闭账及时点，不替公署新建/修复的实款、材料、工期验收背书；施工中资产暴露、分段网络细化和更多灾种仍需另批明确。

## 集成入口

1. 核心资产契约与唯一写入器先到位；合入自然源5d04fc3、85ed007。
2. 开局作者装好分类数量/单位/容量，再调用 `AssetExposureRules.ConfigureProfiles(opening)`，并显式赋housing/work_loss_bp（本批2500）。该函数不添加资产数量。
3. EnvironmentRules.Plan已经调用WaterLimits、HousingPressure和AssetExposureRules.Plan，不要重复外包一层调用。
4. 测试总入口owner增加 `Check("asset-exposure", AssetExposureChecks.Run);`，运行正式 `dotnet build -c Release tests/MingMo.Tests`、`dotnet run --no-build -c Release --project tests/MingMo.Tests`，再跑统一开局/档案/全图对照。本文实证采用隔离临时项目联编真实源码，尚不等于最终冻结全套、Windows或Unity回执。

本线未改World、经济、公署或锁版PR12，未推送/合并。先前新增文件被自动审批拒绝且未执行；经主控明确三处累加授权、读取可用消息证据后仅重试原写入一次并获准，现无该阻塞。
