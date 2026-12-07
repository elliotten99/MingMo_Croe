# NAT-02：独立自然物理正负对照

本轮只新增本域测试、隔离运行器与证据，不修改 `EnvironmentRules.cs`、历史模板、World、经济或公署。自然规则文件与固定 PR12 `700c87952428d14a7afbb5f4fed356ba4b37f63d` 相同（Git blob `0603fb7dd37a18458b172672409f11b0765d054f`）。本分支其余核心文件较旧，验收明确引用冻结发行的实际Core DLL，避免将本分支其他代码冒作PR12。

实际编译目标为net8.0测试宿主、C#8语法，引用既有netstandard2.1 Core DLL；Core SHA-256为 `7e2f9702c23c54a74c1aa7fa1510cfe3dd99276c67ee8ef71f1ae00318a25567`，运行打印规则指纹 `41f5db01c23afd464db18704014e6e77a000d1765dca0f4adbef1253396f6478`。这是云端C#运行回执，不是Unity Player回执。

## 契约与边界

自然继续只读上一期 `PreviousFacts["public"]` 的 `local_recovery_completed`，按Subject核本区，`as_of` 必须是当前月减一；`reconstruction_units` 是供应者已经真实完成的量。自然先有限修旧设施，剩余才能减旧生计积欠，不再扣材料、工资、工时，也不读取新采购或托管状态。核心与制度负责人均已回签沿用此接口。

本测试构造合法供应者契约输入，验证自然适配器及物理边界；不证明原材料取得同意、真实支付、出工与消耗均已发生。它不包含另一个世界推进器，不新增任何正式规则。端到端采购链、原存档World恢复及新候选总测试仍归原所有者联验。

## 实际通过的对照

| 组 | 输入/切断与实际结果 |
|---|---|
| 修复时点 | 两区各有20个声明合成资产，500bp合成有效暴露各实损1。M1、M2均未修；供应者M2完成1单位，M3才各修1。历史揭阳模板未变，500bp不称史实震度。 |
| 有水能瓶颈 | 同一受损开局，仅切掉M2完成事实：M3实用水19/20，实产粮190/200。没有材料或人口副账。 |
| 无水能瓶颈 | 可用土地100中实际粮作90、休耕10，真实需水18；同样实修1，修前/后用水18/18、产粮180/180，保留无增产结果。 |
| 时点与身份负例 | 预排、仅材料交付不等于完工；同月、过旧、同区重复完工均拒绝；M2同单据M4再放入拒绝；一地完工不串修另一地。无新完工下，修复不自动重放；超出旧损伤的输入最多修旧损1，不造新资产。 |
| 三地冻融 | 全冻持续两期、半冻持续一期、无暴露对照。M1冻水12/6/0；半冻区M2才化2，全冻区M3才化3。12期累计根系实用水分别12/12/12，无新增水或重复用冰。每期分离复制的完整自然DTO得到相同结果。 |
| 降水恢复 | 两流域新补给分别减少100%/50%，只持续M1–2；M3均恢复每期12的基准。期末水库存112/124，对照136；旧库存未直接删除，窗口结束也不补造前期缺额。第三流域未被连带施压。 |

所有分支逐期核全域水量、流域水量及液态/冻结土壤的守恒式，并检查缺字段即失败。自然提案不修改输入人口/粮账户；共用分支期初状态保持不变。分离DTO复制是自然状态的独立回放检查，不能替代正式World存读验收。

原 `EnvironmentChecks` 11组和 `EnvironmentDynamicsChecks` 同时实际通过；新 `EnvironmentRecoveryChecks` 3组通过，编译0警告、0错误。[机器回执](../evidence/nat02/environment-recovery-checks.json)含测试源码哈希、Core二进制哈希及完整标准输出。

## 集成与重跑

将新文件 [EnvironmentRecoveryChecks.cs](../tests/MingMo.Tests/EnvironmentRecoveryChecks.cs) 放入原测试项目即可自动编译；由总入口唯一所有者在 `Program.Main` 增加：

```csharp
Check("environment-recovery", EnvironmentRecoveryChecks.Run);
```

我未修改共同入口。可在集成前针对任意真实候选Core DLL独立复跑：

```sh
python -B tools/run_environment_recovery_checks.py --dotnet ../dotnet-sdk/dotnet --core-dll ../regional-release/fixed-41f5/windows-utf8/final-file-replay-_8lf8k9p/cli/MingMo.Core.dll --out evidence/nat02/environment-recovery-checks.json
```

[运行器](../tools/run_environment_recovery_checks.py)仅用已安装SDK引用包、空NuGet源及隔离临时测试项目，不重建/修改被测Core，不联网下载。换候选DLL即可复跑相同物理边界；其余世界、公署、经济、全部开局与平台回归仍须集成人执行。
