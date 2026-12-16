# PM-ECO 定向生计候选

固定公开基线 `c864bf49376fa51aa7dff4a5e49c5a336e0dea98`。本项目在 Linux 上引用同一 `netstandard2.1` 核心。输入、输出均是决策临时投影，由有权调用方提供，钱粮、用工、债权事实仍归原来的 World。

## 接合给 CORE／NAT

- `Planner.Decide(View view, Opportunity food, Opportunity work, Claim claim, IEnumerable<Collection> collections)` 产出 `Decision`。`View` 需提供主体、实际持户、合法收件地址、日截止、已结消费、可用存粮、合法可支银和未占用工时。需求减实耗保留为缺口。购粮意图必须有此前送达的有效报价、真实购买力及数量上限。现存粮、购粮和出工都等 World 权限核验及提交。
- 已结司法执行与普通还款沿原 `FlowPool`／`Observation`。候选核同合同、收付账户、话题、实到时点、实际银额、确切收件地址和付款票 ID，再读取回执的累计已还。案件跟进指查询既有债权处理，无权重开案件、发新判决或扣钱。重复回执不会累计成两份收入。依据字段保留触发改选的原回执 ID。
- 现有 `World.PrivateEmployment` 的 `private_wage_settled` 与 `World.WorkerFood` 的实耗／购买是地区工资群，由等额口粮替换和已结工资构成。尚无把这套群体事实分配到具体人物而不重复计量的接口。由 NAT 提供已结口粮、可用劳动和占用边界，由 CORE 提供稳定持户、日时点调用、收件与事实提交。已知法庭的地区回执也不能授给任一具名角色。
- 土地保留经营与地权持有者，司法保留案件各阶段，信用保留本金和实际清偿，税务保留核定、实征、在途和入库，公共服务保留实作。此候选实际读取的非粮履行为司法收款。其余领域还需要已验证的主体权限和受益者投影；当前没有自动把区域事件授给个人、导入历史人物或执行人物付款。

## 独立短测

```sh
project=tests/MingMo.PeopleEconomyChecks
dotnet build "$project/MingMo.PeopleEconomyChecks.csproj" -c Release --artifacts-path "$PWD/$project/obj/verify"
dotnet "$project/obj/verify/bin/MingMo.PeopleEconomyChecks/release/MingMo.PeopleEconomyChecks.dll"
```

固定普通 1640 初局、种子 0，读到 D960 的原生司法实收。保持同一笔权威事实，测试有合法回执时是否从跟进债权改选出工。体验选择用的主体绑定和另一个工作机会明确为合成；出工只到意向。另测未送达、错收件、在途、重复回执、缺预算、无报价权限、报价过期与口粮缺口。测试核 World 哈希不因读取改变。

## 未具名工资持户接合

`WageGroupCustody.ReadHolding(region, month, residents, wallet)` 复用正式工资持户与结薪锚点，从结薪后离开、死亡的地区实账扣出仍在场的保守下界。工资钱包自己的人口始终为零，代表的是原地区人口的受支配资源。账面银和限用途本金分别读取。工时、工资和纺纱实绩只认原 `private_wage_settled`。普通 1644、种 0，启用既有工资与生计选项，D240 实跑回读江淮 M7 工、银、产出各 1，M8 仍无合法已收购粮报价。这个窗口只证明实薪及缺消息的真实下游选择。

`WageGroupOpportunities.Read(holding, input, livelihood, actualPay, employerOffer, addressedWorkOffer)` 输出无排序的现有生计机会。购买载有原 `worker_food_bid`、货价、量、真实回执。食用自有存粮载有原 `worker_food_use` 和原地区实食上界。续工要求同一工群的真薪凭据、实在可用班次、雇方确已编制的本期有价岗位及独立送达的工群专信；普通雇主计划没有该专信时不增加候选。两份有价机会仍等对方同意。实际工资和工作时点仍是旧规则的月界，未把它换算成日单位。

CORE 的 `worker_group_delivery_enabled` 专送模式仅允许从本地卖方源送达 `group:wage:<地区>:textile_workers` 的真实工群报价。旧模式保留明确买方的地区自送，仅供旧世界流程；ECO 输出保留原收件地址。纳入 INT 需要同截止授权，最终只调用 `PersonDecision.Select`。可用 `Request.Basis` 作候选 ID，工群持户作 ActorId，保留当前许可、独立同意和原票据。CORE 以选中的机会取回原请求的数量、报价、工资与风险依据，再用原 `World.WorkerFood`／`World.PrivateEmployment` 复核。本提交实际接了既有规划器的读点，专送提交和新的 World 调度由 CORE 持权。

保留的实际对照分两层。普通轨只签 M7 真工资与 M8 缺报价。原 `MingMo.PrivatePayChecks --earned` 的控制世界真结 M1 工资 1、M4 收 M3 报价、M5 钱粮交割各 1、M6 在原居民口粮 2 内替换 1。无当前卖方同意、零开盘银、当月届达、无报价或卖家保底时均实交零。另一真实控制履行中，普通商品已结回款 3 扣实际成本 2 得净 1，实际纺纱及实付工各 1；扣收件、耗尽原料皆零薪。受限本金不能充作工资钱包购买力。这些控制世界不代表普通开局续工或成交。

| 接点 | 已有权源和还缺的接口 |
|---|---|
| §10 用工、收入和食用 | 有工资钱包、原工时结算、已付工资、买粮钱货与同一口粮替换。对普通同档的直接收件及新决定真实执行，仍由 CORE/INT 分步接入。 |
| §10 人口 | 有地区迁失和死亡计数及真工群在场下界；欠同一具体人及家庭份额、身份连续和既有日粮同账核准。 |
| §10、§14 产权、信用和司法 | 地区地权或私人持户、债约、实收付款与判执行各有权源；尚无此工资组同一土地权人、追债人或借款人的映射，不能向它分配地区银、抵押权或法庭账。§14 并未全部接合。 |
| §16 税与服务及 §17 迁置 | 保留核定、查收、国库实到和服务机构实际履行的原记录。尚无工资组个人税项、明确的服务受益权、家庭迁出选择和资产处置的权限映射。 |

固定 INT 源的专项跑法（编译到测试程序集，没有复制生产选择器）

```sh
project=tests/MingMo.PeopleEconomyChecks
mkdir -p "$project/obj/int-9fb8ee7"
git -C ../mingmo-people-int archive 9fb8ee74a329f3448114289c60db53eeb29e4872 src/MingMo.Core/People/Decisions |
  tar -x -C "$project/obj/int-9fb8ee7"
dotnet build "$project/MingMo.PeopleEconomyChecks.csproj" -c Release --artifacts-path "$PWD/$project/obj/intverify" \
  -p:PMIntSources="$PWD/$project/obj/int-9fb8ee7/src/MingMo.Core/People/Decisions"
dotnet "$project/obj/intverify/bin/MingMo.PeopleEconomyChecks/release/MingMo.PeopleEconomyChecks.dll" --wage-group
```

该组合用真实旧工资账与明示合成的动作对照，包含 INT 在同预算下收到合法报价可选、对方拒绝和错收件不选。新专送 World 仍需同版独立复跑。

## 非工资持户的土地与实际租收

`TenureRent.ReadOwnReceipt(PrivateHolder, Account, RentAccount, FlowPool, Observation, month)` 只从同一既有持户投影已结租款。原租约的付款人与领款人、款票、到达日和收件都须逐一相符。封套仍是旧地方官署，具体可核的是该票明确标明的权利账户。具名人的付款权限仍由现行 CORE 投影决定。返回的是已到账原银和根据收到回执可知的欠余，既不会发新银，也不会替人申请继承、续租或借贷。无工资状态的持户可用这一权源，不经过 `WageGroupOpportunities`。

定向 `--tenure-rent` 使用旧 World 的南京继承与两层租约。从同一普通 1644／seed 0 原生档，在对照支只扣一份南京待送继承裁断，其他原账与人口相同；在正常支由有权机关执行。核原经营者、未来应领持户、旧租约持有范围、原租票实际到账和下一期领款核销。该反例拒绝的是未获送达的权源，未引入虚构的继承人同意或拒绝。地权继承、经营使用与租约收款是三件事。

沿上段默认 build 后运行

```sh
dotnet tests/MingMo.PeopleEconomyChecks/obj/verify/bin/MingMo.PeopleEconomyChecks/release/MingMo.PeopleEconomyChecks.dll --tenure-rent
```

## 收租后的信用选择与自产消费

普通 1640／种 0 的短档只跑到 D360。南京原地权持户实收租银 2 后，原信用规则发出 `stat/9/region%3Ananjing/region%3Ananjing/credit_terms/private%3Ananjing%3Aland_title`，在其持户账留 1 银后可报季节工本额度 1。至 M12，无该持户对南京的实贷。额度是已有意向和规则结果，谁借、是否实际承担债与谁支付仍以另结票为准。候继者不能用此老租款取得权限。上一条 1644 开局在十二月，其 M20 已出原规则时地窗，不能把后来继承人的收租自动延伸为同一季借。

`RentCredit.ReadTerms` 读入准确持户、原实租凭据和原报价，核同账户、同地域、时点、已收、现有可支上界。提给 INT 的内容为 Lender、Borrower、Terms、RentReceipt、Limit；CORE 才能对匹配的实际申请与现金划转另行核验。契约还贷、工作本金、公款、劳役和个人任用各有独立权源，此投影不生成这些权限或收入。

`OwnFood.ReadCommitted` 核同地区原账户、相邻原批次、鱼／畜消耗和对应粮食实际累计，分开新产出与下一期可用库存。`OwnFood.OfferStock` 只在同一持户、同一既有口粮授权及本期余量内提出使用自己存粮的机会，沿原扣账者结算。中原 M3 自产转粮 2，M4 无新增农产、开仓 2 且实耗 2。该口径是地区聚合消费。混仓时保留总量账，不能给一户推断具体粮源，也不以核准占用冒充已经吃过。

沿前述默认 build 可运行

```sh
dotnet tests/MingMo.PeopleEconomyChecks/obj/verify/bin/MingMo.PeopleEconomyChecks/release/MingMo.PeopleEconomyChecks.dll --rent-next
```

## 已付公款与册务经办

`--public-funding-use <输出目录>` 从现有南京册务测试开局自然取得第一笔已付委办款。复用 1627、种 29 的公开开局和明确设置的文书人数及规则开关。前缀为提款已经交割、地方通知尚未送达的原生存档。对照只扣这份通知。

检查同笔银在两臂的出库、实收与办事时的同额地方开账。正常臂须由有权经办群体执行勘查，消耗一份册务额度和实际工时。对照臂没有本笔委办的工时权源。再查正常臂读取该勘查结果后选择等待主官，两项办理各有权限。额度计办事容量，账上没有具名者工资。输出共同档、两终档和带原单号、账户、实办记录及等候意向的 JSON。

```sh
project=tests/MingMo.PeopleEconomyChecks
dotnet build "$project/MingMo.PeopleEconomyChecks.csproj" -c Release --artifacts-path "$project/obj/verify"
dotnet "$project/obj/verify/bin/MingMo.PeopleEconomyChecks/release/MingMo.PeopleEconomyChecks.dll" --public-funding-use "$project/obj/public-funding"
```

`--public-funding-request <输出目录>` 使用同一经济开局另取 D150 原生前缀，只截南京向明廷发出的 M5 待送册务申请。输出两臂按月预算、中央实际拨票、地方实际到账通知及办事事实。原 M5 申请不再成为拨款依据时，仍须用实际后备申请、不同拨票及下游事实判断钱或服务有没有变化。此干预验证的是申请知悉，对实际拨款额度没有直接设值。

`--public-funding-request-window <输出目录>` 使用同一受控开局，从任何有效南京申请送达前的 D60 分支。处理臂逐期只扣南京送明廷且当拍尚未送达的册务申请，到 D330 停止。期间其他项目、其他地区申请与真实拨款到账通知均按原规则办理。比较实际拨付、到账及原单号可勾稽的专业工时与后续案件。该对照改变的是地方申请的可见集合，明廷可以改选其他地方。

对固定 P08 回执执行 `python -B tests/MingMo.PeopleEconomyChecks/verify_funding_request_window.py <输出目录>/receipt.json`，可核北京实发、南京与松江实收、知悉、勘查工时及下期等待，无需重启模拟。

`--clerical-arrival-short <输出目录>` 复用旧案的 1627、种 27 与职业构成开关。两臂仅将江淮期初文书设为 0 或 24，南京两臂均有 1 名初始文书分类。原 Game 推进至 M12，导出同票实发实到、少量两地人口和工时、申请、国库实付与原办事事实。保留无匹配票或办事分化的真实结果，不调种子。用 `python -B tests/MingMo.PeopleEconomyChecks/verify_clerical_arrival_short.py <输出目录>/receipt.json` 独立核固定 P08 回执。同一批票和实际专业工时支持地区层面的办事因果，无法识别单个受任人。

## 已达群体的招工范围

`--addressed-paid-work` 先核 ECO 读取已达的原招聘、独立雇主授权、有权收款的工资持户以及实有可支现金。招聘原单与收件使用相同 offer 和 business ID，续应保留旧履行通知的引用，交 INT 核其实际收达。普通工资群可能用原地区聚合原账；新增招工读口仅接受具明确权源的私户，不把地区款或公库银用作工资。

常规 Release 构建后的 `--addressed-paid-work` 同时运行 ECO 读口与 INT 的 `WageWorkDecision` 联合对照。联合证人取 1640／种 0 南京→苏州的真实既有迁票，到达 9 人，当期可核在地 8–9。受控雇主、收款权及定向招聘使用其原群体地址，作用限申请候选。联合反例只撤当事权源、错配迁票或收件、消费同事务或扣前次付款知悉。运行不会把受控持户、招聘或工资写入普通世界。

普通业务已有实际工资与食物后继读点。新增迁入群体自有工资账户、雇主真发招工、受权收件、岗位占用、工作、付款与后续通知仍须经由共享核心的单一生产提交入口。

## 实售净款下的受限纺工清算

`--addressed-payroll-settlement <输出目录>` 固定 1644／种 0 的既有开局及经济开关，运行到 M18。输出东南私商的真实净回款、到达票和工资权源原账。这个窗口没有东南实到迁票或生产定向招聘。受控部分使用同地已有工资持户的显式权限，已收的实际私商份额及实际工效形状，检验清算分配。输出中的应扣和应付是给 World 的同额指令，尚无生产过账。

`AddressedPayroll.Prepare` 只接已知原招聘、同一主体选择和真实商业回款，校对实际结清票、实收通知、成本核算与注册私户。共享清算先扣同拍其他已占资源及应付，再投影原 `commercial_proceeds/<通知ID>` 的剩余份额、自由银、已授权原料、可用工和机具。部署时由同一 World 草稿按稳定业务 ID 独占，并以原行业入扣确认本单确实消耗的工料和交付。

`AddressedPayroll.Close` 接已确认的本单工、料、产，输出同一旧净份额应扣、本工资持户应收及未用额度。实工为零释放整笔占用，份额耗尽或已结事务拒绝。只有原 World 在同一提交真正借贷记账之后，才能从实际产出和付款生成发往本组的确定回执。开路及住房承载可改变迁入机会；迁票和在场不会赋予工资账户、雇主授权或材料权。

## 已结工资与原组收件

`--addressed-payroll-receipt` 检查唯一 World 工资提交与 INT 的同组续应之间的读口。控制样件明确提供已结物账和送达记录，分别核私户实际银减、原净份额实减和工群银实增。原工、已达招聘、结算、业务及领款账户须一致。实付后没有送达时，钱保留在工群账，依赖原回单的新应工不解锁。另验受领范围、漏记实增和重复提交记录。

同组生产读入口为 `AddressedPayrollReceipt.Read`。World 真提交后在结算行同时保留 `payer_silver_before/after`、`payee_silver_before/after` 和 `margin_before/after`。同一受领地址的原话题为 `group_paid_work_outcome`，引用原业务和原招聘送达 ID。这些行只作实际结算的归因证据。受控读者不创建出工、银账、工资通知或岗位。

P12 的同一次 `--addressed-payroll-settlement` 普通运行导出 M7、M12、M16、M17、M18 五份十九区账。月份均为模拟批次。按 `python -B tests/MingMo.PeopleEconomyChecks/verify_operating_cutoffs.py <输出目录>/ordinary.json` 验地区开仓、实际耗棉、私户自有旧棉、先前收件、真私商净余及地区工群实工资。原生 `MINGMO1` 可同配置续读，恢复时内核仍从开局回放。只做横向复核时读取该 JSON 即可。

`--addressed-payroll-receipt` 同时检查回单引用的私商实收是否在付工前可知、现金流是否实际结到同一雇主、净份额是否来自原实售成本及费用。同日才到报、错持户、只引用净额标签、毛收入掩盖真实成本均拒绝。这是同组已付回单的复核入口，普通迁入者权源仍须另外成立。

### 原资金和工资的按日读取

`AddressedPayroll.ReadOperatingFundsForDay` 只读已知、未用的原商业净份额，仍受原账户工作本金和唯一 World 给定自由银约束。`AddressedPayrollReceipt.ReadForDay` 从当前日之前的已结世界读取原工资，保留工资实际送达批次的日期及身份，供同日轴的选择祖先引用。当日尚未提交、声称的非已提交日期、错源、未来时点及已过期回单均不能使用。旧月结记录只认它真实提交的那次日期。

`--addressed-payroll-receipt` 在原回单短验内追加次日可读、月中继续、跨期和明确到期对照，并实际调用原 INT 续应选择。没有新增日内工资投递、买卖、排期或财物写入；本读口不提前结算旧薪。

`--settled-wage-food-lot` 检查日粮计划能否追溯工资持户已买未用的粮。只读当前日之前的已结购粮和原结薪批次，用购粮批期初钱包找原付薪，不受后来实领另一笔工资影响。实际买方、卖方、银粮、原工资引用和在场扣减锚必须吻合。域级夹具核已购、同日未结、无购粮、错持户、未实付、重复记载和冻结退出数错位；不推进世界或另扣粮。原地区团体实薪不等于该团体已收到定向通知，也不产生迁入者私款资格。

`--wage-payment-notice` 检查工资组确认能否从同一批已结工资进入实际收到的日切点。地区、工资户、原工资和实用资金来源须吻合。待送、扣件、错户、错提交、过期和缺原工资一律不能证明当事者已知。工资钱包的支用仍由真实在场与最新余额约束。此入口使用域级凭据，普通世界的发信、送达与实付由 CORE 原进入口验证。
