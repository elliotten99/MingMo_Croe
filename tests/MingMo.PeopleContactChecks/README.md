# 地方联系与行程短验

在仓库根运行 `dotnet run --project tests/MingMo.PeopleContactChecks -c Release`。专项调用生产内核的只读规则，判定结果供 World 审核转换。用例中用于举例的冷却天数由场景显式提供。

- `ContactWorldEvidence.MigrationArrival` 从已结迁票获得目的地与实际结算日。基线 1644 年种子 0 中，西南迁四川第210日出发、第240日到达、第270日四川收到报告。途中重载后得到相同世界状态。旧票只提供地区粒度的人口实流。
- `Received` 校验原收件地址与实到日，`OpenCredit` 校验同一日的债权持有人、实还与在途额。额度或收信人属于地区或持户时，人物不能由同名或同地继承这份凭据。
- `LocalContactRules.Evaluate` 接受一处具体场所、一个目标与观察者、日截止和权威凭据。`AtPlace` 与 `Completed` 需要 World 提供各当事人的实迹和已完成互动。具名案例采用明确的测试参与者；本基线的聚合迁票和地区收件均不能生成这些记录。
- `RequestedLevel`、`Activity`、`PrewarmSite`、`WakeForDeadline` 与 `MayRequestMergeAudit` 各有独立含义。`Sources` 是供 World 复核的原件引用。合并审计要求主管确认依赖检查完整，目标仍在本地、观察者已离开外界限、明确的冷却期已过。已开未结义务、真实在途、关键身份和深层关系各保留其相应约束。接收建议的 World 独立核验覆盖版本、身份、守恒与原子提交。

此项目未运行具名人物的权威转换、Unity UI 或 Player。

### 普通参与者来源与原收件

单跑本轮用 `dotnet run --project tests/MingMo.PeopleContactChecks -c Release -- --native-links`。用例运行1644年种子0、关闭历史外压的普通开局，采用开局原有的人口、住房、资金和岗位。

| 接口 | 原始凭据 | 返回范围 |
| --- | --- | --- |
| `NativeParticipantEvidence.SingleArrival(closed, flowId)` | 实际迁票、发运批、当前结算批；当日为月结日、人数恰一 | 原票ID、起止地区、真实抵达日、已有群组分类（若有）。供 World 审核本次实际事务是否需要追踪这一参与人；首次明细的起点在此刻。重复读取只返回同一候选。 |
| `NativeParticipantEvidence.Read(closed, flowId, observer, noticeId)` | 同一实结业务流、实际已达的原收件地址、同一事实月份；追索和地租还须核债租当事账户 | 限原收件单位阅读的本批迁入、货款、租付或司法受偿。数量是这张合并报告的总量。剩余债权数使用报告时点的本金和累计清偿。 |
| `NativeParticipantEvidence.ReadReception(closed, observer, noticeId)` | 属地发给来源地的已到接纳答复及原来各份已到邀请 | 申请、可接纳、拒收人数和各原始邀请。若一份答复合并多个用途，保留整份统计范围。 |

普通开局同向出现两种边界。西南第7月发往四川7人，第8月到境。保持人票，单扣对应四川地区通知，到第18月，引用它的后继报价由1份变为0份。两支实结社区交易均为2笔、3粮。次一张票在第8月只发1人，第9月第270日实际到境，这才给出可由 World 前向追踪的单人来源。具名、家庭、先前生活、在屋入住、个人受信和自愿受助各需各自的凭据。受理时属于个人还是地区、已分出的人是否仍在匿名余量中，由持权的 World 在提交点裁决。

地区贸易、租付、债务和法院收件均保留原业务持户和原地址。读到地租收据不改变土地产权；同宿不是个人接纳同意；先前旅程和之后折返的两张匿名票不能自行合成同一人生轨迹。专项分别打印普通档实际出现的业务与受控司法负例。原生首18期没有直接观测到的工户、家庭愿意安置等决定仍待实际程序提供。

### 地方册务角色

在 CORE 的公共域读点 `f4c04a9` 与本模块合版后，运行 `dotnet run --project tests/MingMo.PeopleContactChecks -c Release -- --office`。测试启用既有的1627年种子29合成职业构成和现有册务试点，并设置 `regional_office.role_decisions=1`。缺省沿用原经办路径。地区政府为原册务试点，角色地址仅用于同一群组选择器；机关收件仍由机关持有。

南京第8月国库实付2银后，由同一存档仅截留给本地机关的拨款回报。正常支第10月临代受托群体用原专项一工次实测，截留支当月未办。第11月正常支从本署的现案登记读取上次测核意向，原测核角色没有正职签发权，继续等待。已办结果用 `LocalRegisterParticipation.ReadCompleted(state,month,region,intentId)` 检查。经办来源包括该期机关/资格工时、实际业务、原专项送达及国库实付池；单有申请、采购、意向或待职均无已办结果。姓名、家庭和群组内究竟哪一位居民工作仍未知。

### 已实测册案的职务往返

运行 `dotnet run --project tests/MingMo.PeopleContactChecks -c Release -- --case-contact`。默认短验也执行这些分支。该专项复用既有松江 1640 公署夹具和实际 `PublicWorks.Plan`。送达月、两份来信和已投入班次由夹具逐期给定。正式 World 的路由、回放及普通开局出现频率须分别复核。

同案的原临代实测、现权和已报到任命分别提供证据。双方只在本案有职务地址；姓名、私人知识、家属均未测得。M6 发函、M7 到、M8 正职答复、M9 回函到，M10 调查方在自己的读点用发答批存下的决定与已收到的回信呈签。正职仍须选办，当期有原专项和可用工班才签证。回信已到但当月无工班的分支，在下一期恢复原班次后才办理。在其余分支中，未收邀请、未收回函、明确拒绝、错案或到场证据失效均保留原已花的一次测核。关闭新选项时照原职务程序签发。

共享入口为 `RegisterCaseContact.IsAddress`、`TryLocation`、`Authorizes`、`CanReceive`、`ProjectDeliveryCuts`。地址以业务、职责和原任命限定。合法收件只向该次业务的相对方投递，实际签证或核对失败的已办凭据分别记录原案 `register_contact_case`、收到的回信 `reply_receipt`、调查方呈签意向 `register_contact_proceed` 和正职本次经办意向 `role_intent`。

### 旅客本人申报与受理（专用夹具）

`dotnet run --project tests/MingMo.PeopleContactChecks -c Release -- --resident-declaration` 使用同一单人实到来源与同一读点，对照玩家实际提出本人到场申报、未提出、申报未送达、机构有权接案或拒绝。签收方应有该地真接纳班、时限内自己收到的报告、当期真实办理权及可用能力。正例产出的待决责任只有向该旅客答复本案。住房、粮食、亲属、姓名及过去经历保持原账。World 提交者负责核实当前本人在场、原身份只占一人，以及受理是否发生在实际提交点。

旧提交 49829d6 保留此受控设定。当前该设定仅编入测试；灾后接纳班的执行报告没有授予受理旅客本人申报的普通权限。普通无玩家绑定、只有技术性表示授权、去向不再能证明的旅客均不能在该入口形成已受理案。普通 World 是否实际发函、收达并转为 L2，须核同一正式事务的独立回放。

### 原档中的跨地民事往来

`--archived-civil-case <原档目录>` 比对同一存档中一件到期债务的正常送达与单断。检查原债本金和到期日、属地诉件、听审各阶段、执行所用授权、实际到账、各方自己的回款报告，以及随后收到的授信条件、新请求和实放。输出区分报告的发出期与接收期，列出发送方、法定收件方和持款方。

真实收件通过既有 `ContactWorldEvidence.Received` 进入 `LocalContactRules.Evaluate`。群体在其收到的时间才可被这一事件唤醒。地区持有方和当地法院的交易或裁断不能证明无关个人参与。

### 产权申报的投递边界

用 `--title-petition [证据目录]` 运行。普通新档检验当地区累计死亡达到旧阈值时的权属和来信。显式旧例先由土地规则按合成条件生成申请，再从同一原生存档单扣发往属地的申请，复核已提办、送达、法院立案、出令及土地实际执行的各自日期。提供目录时保存切点原档。案中列出的当事持户、代为申办的授权、自然人实际选择与送达机关是四种不同的证据。

`--title-standing` 仅推进 1627 年种子 29 的原册务场景至第 10 月，取南京临代已经实办的测核、属地收到的专项拨款、同地另立的持权账户与地块版本。用原决策器回读这一日的经办权，分别检查换人、换事项、换标的和有效日结束。账户被改写为个人地址、声称同姓且亲近的申请人均为反例输入；该检查没有向世界提交私人的产权申请。

### Holder and agent filing

Run `--title-filing` to check personal standing at the ordinary public-works civil intake, including the existing civil-justice regression suite. The controlled inputs combine the opening's registered title with a separately supplied personal binding, an optional limited agency instrument and a delivered request. The acting district rechecks the binding, the instrument, the recorded holding and the available hearing budget before accepting. An accepted review has no award or execution authority.

The personal projection is absent from ordinary public inputs. The `--title-petition` check separately runs the original opt-in regional succession through a real World and withholds its original petition on a second branch.

### Sending a single holder's request

Run `--title-dispatch` for the sender check. On the ordinary 1644 opening it reads one settled month of title records and queries the proposed personal address. For the controlled positive the test supplies a separate holder-to-person registration and a committed personal decision context with permission for the same parcel. The choice identifies the case, legal holder, parcel, right version and requested share. A player-controlled choice also requires its own command. Revalidation can return a one-case, one-period-lag proposal carrying the registration and intent references. Waiting or loss of authority returns no proposal.

Delivery and court intake are separately checked with controlled mail. The current World has no personal title address or registered sender for this route. The anonymous arrival player seat is scoped to representation. Ordinary private account IDs, a regional estate notice, and the proposed message cannot establish personal title standing.

Run `--title-person-source` for the native source boundary. It checks ordinary holdings, then combines the existing representation-only resident option and synthetic regional succession in a single 1644 world. The check follows the actual solo arrival, its permitted representation change, the transferred parcels and the district recipients, including an arrival and later transfer in the same district. It supplies no synthetic owner-to-person binding, personal inbox or mandate. The diagnostic gives the filing gate its original committed cutoff and a real same-district holding to distinguish a missing binding from a missing parcel. `--title-dispatch` remains the separate controlled adapter test.

### Controlled filing through the local court

Run `--controlled-title-mail [output-directory]` for a native World fork. A separately registered controlled person, a case-specific title instrument and a separate filing instruction must agree with the current parcel and holding. The check follows original envelopes through dispatch, delivery and court filing. Withholding one envelope leaves the other cases deliverable. It also checks a revoked instrument, repeated instructions, original title ownership and native replay. The optional directory receives the shared pending save and both final saves.

Run `--title-mail-order [output-directory]` for independent early and late instructions to the same court. Case A leaves at month 2 with a three-month delivery time, case B leaves at month 3 and reaches the court in month 4. A repeated instruction for A cannot replace its pending envelope. The check records the month 5 custody result before counting delivery or filing. A second, explicitly synthetic opening partitions 192 existing grain units between two regional stores, preserving total grain. Each opening uses all seven original domain rules and has a shared-save branch withholding only A.

### Same holder, two cases, one local court

Run `--local-court-window [output-directory]` for a twelve-month comparison. The ordinary opening has a registered title account and a separate operating interest. The controlled opening binds one existing resident to two case-specific instruments and partitions 192 units of existing grain from Jianghuai to the steppe. Both arms keep the same opening stocks, legal roles, office staff and treasury. The second branch withholds only the first envelope after dispatch. The check traces both filings, the district's demand, treasury disbursements, cash receipts, office spending, residence evidence and actual payee of rent. An optional output directory receives native saves and the monthly, payment and rent records.

### A fresh appearance in an already filed title case

Run `--controlled-title-appearance [output-directory]` to compare two branches from the same pending envelope. The controlled evidence has three independent inputs: the district's limited witness mandate, the applicant's dated voluntary attendance, and a contemporaneous observation of that same applicant for that same previously delivered and filed case. Ordinary openings supply none of these instruments. The court checks its current jurisdiction, the existing title version, expiry, residence evidence and intervening population loss. Two competing case appearances for one person in the same monthly window produce no eligible report.

The case-local report follows the normal World queue. Withholding only that report changes whether the original court spends an already appropriated session at its next eligible hearing. Both branches retain the original unresolved population record, the other pending case and the same parcel holder. The optional directory receives the shared native save, final saves and the case receipts for both branches. The controlled sighting is an input to this example. It does not establish a general-purpose identity register, and it cannot create title or authorize a transfer.

`--ordinary-rent-receipt [output-directory]` forks one current-baseline opening after a private title-holding account actually receives rent. Only its original rent notification is withheld. The check follows the operating and title holders, the same cash payment, the later local seasonal credit terms and the borrower's actual requests and settlements. The optional output contains the shared checkpoint, original IDs and a per-month comparison. Both holdings are aggregate accounts.
