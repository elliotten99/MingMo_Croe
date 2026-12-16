# 全域开局与核对

```csharp
using MingMo.Core;
using MingMo.Core.Continuity;

var requested = new WorldOptions { StartYear = 1627 };
var prepared = WholeWorld.Prepare(requested);
var world = Game.OpenNew(prepared, Game.WorldBaseline);
var continued = Game.Restore(world.Save(), out var actual);
```

`Prepare` 为新开局复制参数并补齐可用的联动选项。再次准备同一份结果不改变内容。存档按其中的实际参数恢复。未使用这个入口时，五个原有版本的准备规则均不变。开局年份、种子、地理情景、救济、史料、冲击、封路及用户已选的开关沿用输入。

## 选项清单

| 联动 | 预设行为 | 约束与凭据 |
| --- | --- | --- |
| 时钟及原有业务 | 继承 `daily-world-v5` 的日食、日阶段、工时、土地、地力、契约、课税、邮递、运输、救济专款等规则 | 两个日时钟是 V5 的必要条件。原有课税、资金约束和实收回执继续生效。旧月结收租的 `private_rent_choice_enabled` 在 V5 已由日契约接管，不额外打开 |
| 建筑存量 | 打开 `building_assets.enabled`、`local_crowding_new_build`、`marginal_local_use`、`defer_uncommitted_granary` | 后三项顺次依赖前项。沿用 `BuildingOpening` 的四类合成容量与暴露模型，查开局证据 `source/synthetic_regional_buildings_v1`。住房容量按开局人口计算，仓容也受开局粮影响。更改结转粮时这两种开局条件不可混称单因素 |
| 修补与采购 | 打开 `repair_procurement.enabled` 和 `material_market_feedback`，默认 `mode=purchase` | 沿用原有拨款规则和本地专户，保留 `funding_enabled=0`、`gift` 或 `refuse`。仅同时有建筑和采购时默认打开 `building_assets.reconfirm_expired_project` |
| 财政与反馈 | 打开 `cabinet_opportunity.enabled`、`outcome_feedback.enabled`，两者均开启时默认启用 `cabinet_receipt_order` | 复核已送达回执及共同预算。当地安置与经济端反馈仍分别受各自的 `shelter_feedback_enabled` 限制 |
| 雇佣与生产 | 沿用 V5 的 `private_employment`、`earned_livelihood` 和工组收信。收益入账开启时默认打开 `production_attribution_enabled` | 按工资实付凭据核对纺纱产出。未给原料指定虚构购价或成品买家。原有试工上限、买粮和送信控制均保留 |
| 迁移资格 | 沿用 `qualification_transport` 两组登记。允许迁移时默认打开 `resident_mobility_choices.enabled` | 留居、等粮、求迁共用同一需求。迁出资格人数核对实际在途人口 |
| 可选职业细分 | 只有调用者显式启用 `population_composition` 才默认打开 `systematic_migration_sampling`、`regional_office.role_decisions` 及依赖角色的 `case_contact` | 必须另给每区 `initial_clerical/<区域>`。由原有开局器校验人数及适用年份。与普通资格迁移互斥。保留显式禁用细分子项的设置。合成在职培训授权 `in_service_clerical_training` 仍须单独指定 |

预设不指定粮食前期结转、极端口粮暴露、额外人群、职业人数、培训授权、迁入资历、亲属协议、模拟履历、预置债项或淮河冲击。保留调用者的独立输入，原有开局器负责其领域校验。预设管理的二值开关只接受 0 和 1。关闭上游时不再默认启用依赖项，显式同时要求不相容的选项会报错。预设无法验证合成初值与史实相符。

## 运行与证据

```sh
dotnet run -c Release --project tests/MingMo.WholeChecks
dotnet run -c Release --project tests/MingMo.WholeChecks -- 360
```

第一条在 1627 年、种子 0、无额外冲击和结转粮的设定下运行 180 天，第二条把结束时点设为第 360 天。可指定 30 的正整数倍以按完整经营期核账。测试单独使用零文书控制表及可选冲击参数验证隔离，不带入主试跑。

程序输出实际参数、月末存量、在途票据及各类凭据计数。逐日查世界汇总，终点另从账户、签单托管、粮款在途与月报重算人粮银。供役粮在账户累计消耗中已计入，在月报中需与家庭食用分别相加。测试还核对开局和日内恢复、住房分组、工资和产出、内阁预算及收信方，并故意篡改一份脱离世界的专户余额验证拒绝。业务计数为零表示样本期未观测到。经营期、完整历年及历史校准需另行区分。
