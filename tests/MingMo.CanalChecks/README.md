# 水渠联测

`dotnet run -c Release --project tests/MingMo.CanalChecks` 在已接通的 `daily-world-v5` 上运行。命令末尾加 `-- season` 可单独复跑授权日期对照，加 `-- ordinary` 检查无探针时的申请、实作及缺料。

## 条件

设置 `WorldOptions.Parameters["v5/canal/" + 地区ID]` 的 `Record`。下表数值均为合成检查条件。只改变一项时保留其余输入、种子和开局。无探针地区在累计实放水达到六倍标称月输水量后出现一次淤塞，损失四分之一容量，最少一单位。上次工单须已结薪、回报并复盘才能再开单。损害与月度洪损分列。

| 字段 | 含义 |
| --- | --- |
| 数值 `damage` | 期初损失的输水容量。省略时探针按全堵处理，无探针按零处理 |
| 数值 `effective_day`、`last_day` | 领料权限首末有效日，两端都包括 |
| 数值 `grant_received_day`、`inspect_received_day` | 领料、验收文书实收日，零表示未达。次日才可读 |
| 数值 `care`、`handover`、`refuse` | 指定工人两段照护义务、双方同意换手、工人拒绝该邀约，均为 0 或 1。交接仍需替代者在场且有空 |
| 数值 `wage`、`stock_limit` | 整班工钱与套件领用上限。一次需木、铁各一。上限无法补足实际缺料 |
| 数值 `deadline_day` | 首次作物用水观测窗末日。省略时从申请日起计十日 |
| 文本 `origin` | 工人出发地区。默认同区，跨区需有直达双向道路，单向封路允许未结 |

`season` 保留默认开局余粮和农户账，合成堵塞量为 30，观测窗截至第 40 日。两组仅领料权限首日不同（第 20 日或第 55 日）。第 150 日登记第五个月地租，第 151 日两组都应有足额已付或在途款。第 152 日才用前一日结账数复盘，排除欠租对下一期认捐的影响。第 300 日核对后续工单。

## 读取

`World.State.Domains[World.DayFrame]` 中的 `canal/{地区}` 是本单，`canal/previous/{地区}` 是前单。按 `request` 追溯 `Batches[月].Facts["canal"]` 中相同 `Basis` 的回执，`day` 保留实际发生日。缺少该事实组表示该月没有对应事件。

- `sent_day`、`registered_day`、`released_day`、`worked_day`、`inspected_day`、`reported_day` 分开表示申请、登记、领料、实作、验收与回报。未办时看 `stage` 和 `reason`。
- `offer_sent`、`offer_day`、`arrived_day`、`return_day`、`paid_day` 分别追踪邀约发出与收到、到工、返程、工钱入原籍区合并账户。三程各有 `offer`、`work`、`return` 前缀的道路和停运日数。预约中的工钱、套件分别在 `wage_held`、`held_kits`。
- 一天四个本地时段，低位在先。`travel_mask=1` 表示第一段赴工，`work_mask=14` 表示其余三段连续实作，`care_mask=3` 表示前两段照护。跨区整日行程另计。原籍 `local/{地区}` 的 `canal_today` 由 `canal_away`、`canal_shift`、`canal_care` 和 `canal_office` 四项组成。对月批累计为 `canal_workers`，未拆分工日的剩余时段按保守口径不再外派。
- `dispatched_day`、`water_day` 指验收后首次实际放水与到田。`missed_day` 表示观测窗内首次作物用水不足。土壤余水可能让延误没有实损。产量取自实际作季月批，分地区登记，不推算具体农户的播种日期。
- `harvest_day`、`review_day` 追踪实收与回报后的租账复盘。`assessed` 分为 `rent_paid`、`in_payment` 和 `rent_uncovered`。受损作季如果观测窗内也缺水，或应付租金尚未安排，下一次本区不认捐。可查 `next_willing`、下单 `pledged` 及实际办理结果。

这些条件验证聚合地区账目的时间和因果。默认磨损、合并区户、每区一名受邀工人以及作物观测窗均为试验尺度，不能据此估计明末地方实际损耗、历史工价、个人迁徙或播种率。
