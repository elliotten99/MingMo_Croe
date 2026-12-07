# 共享 C# 世界和迁移验收

宏观验收先运行关闭所有具名执行器的世界。正式核心为 `src/MingMo.Core`，只有 `World` 能改世界事实。CLI 与测试引用同一项目，进程中无需 Python、模型服务、Unity 或图形界面。原 Python 发布基线为 PR #7 `f058335`，开局数据迁移对照树 `762b9e8`。公开的工程文件保留规则必要的摘要。

|固定对照与职责|C# 接入|迁移含义|
|---|---|---|
|地区/政体/通路/年别内容，宏观地理 `53cf014`、正式初值 `762b9e8`|Geography、OpeningRows|同键核 19 地人口、粮银及法理、实控和 6 府库现金；三处半干旱水系的季补给、地区持证员额明标为新增合成参数|
|自然与社会 `52726a7`、社会参考 `055e078`|EnvironmentRules、Society|水在库、土壤、在途、蒸发和作物取水分账；产量和人口由同一月结算；技能、照护、学习分占有限劳动|
|宏观流通财政参考 `c691f2b`，明细税参考 `668abe1`|Economy、World|真实入池与托管、售粮钱返还、汇款、应征与欠征；同一通道和经办能力由候选业务竞争|
|政治机制及聚合参考 `3c6ffbc`、`f6c7952`|Polities|多方自主目标和预算，聚合实际拨付、承认、征权与经办分开；有到达期的统计产生下期选择|
|条件史参考 `098ad46`|History|作季/地年压力、地方实际饥缺、1644 对照三类。角色只见本档已发生的观察|
|公费与管辖复核 `3d013d2`|PublicWorks|公费须实到，维护/复核用工才改变下期能力，实际支出由同一账本转移|
|独立验收参考 `9d9f2ec`|WorldChecks、verify_cli、check_opening_migration|从持有人、区域、在途和产耗独立复核；分别验公开入口、分段、重载和普通跨年|
|已发七区第33日真档|LegacyInspection|识别格式、内容摘要、实账和未达原件。不同粒度的辖区扩展、未结合同/知悉范围及受托人缺少可逆映射，不能静默转换后续事实|

## 存档与加载

正式存档保留规则及内容身份、开局、种子、进度、已记录的外部干预与规范化全态校验。载入按同一时钟重演并核验，恢复成本随经历的批次数增长。重复截止日不能重复入账。Python 第 33 日档原始 SHA-256 为 `1401f09900a5176d7243980580b2861193e1c9108501011fa5203846b0e1e025`，来自 121548 字节的原始发行包，源包 SHA-256 为 `0a05ed6e5fd4f8a0f1c5c3809d2b6a14a14f78df296cf28a5bf19b4450344048`。诊断读取不会更改旧档。对照实账不承诺两种规则会在下一期产生相同世界。

## Unity 与正式验证

程序集中不引用 UnityEngine 或 MonoBehaviour；引擎可调用 `Game.Open`、`World.AdvanceTo`、`World.Save` 和 `Game.Restore`。源码包含 asmdef 与供托管裁剪使用的 link.xml。部署进实际 Unity 项目前应记录 Editor 版本、API Compatibility Level 和后端，同种子核终态/账簿摘要及核心标识。在一个独立项目中验证即可。[Unity 2023.2 API 配置](https://docs.unity3d.com/2023.2/Documentation/Manual/dotnetProfileSupport.html) · [Unity 6.0 兼容配置](https://docs.unity3d.com/6000.0/Documentation/Manual/dotnet-profile-support.html)

历史标定、全套民间信用/延期清偿、产权与产业、复杂制度承接及具名细化有各自验收边界。核心的 .NET Standard 编译、两套操作系统的 CI、实际 Unity Player 和 OhMyGame 试玩是不同证据。
