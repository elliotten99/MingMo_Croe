# DATA：既有资料、查询与域外接触契约复核

Issue #9；本线独立 `feedback-data / agent/feedback-data`。代码基线 `8a37a6ecfb45ff9bc116f6c26071f6288914d7c4`、树 `33ac51c7a29a55f81fac306836e91d1965aa050d`，实际规则指纹 `6d4ee42586711f6756a63d22afdcf11fa37c1067a6e1c9d942d160e23ac95762`。这不是先前PR13的4f12、ce14的444d或后来联合版8af。只写本页和 `data/feedback-data/` 派生取证；没有修改C#、公共查询工具、地图、制度或运行数值，也没有推进任何世界。独验另签。

## 正式设计的实际读回

本批经正式Library检索并读回相关正文，未从本地旧稿代读。稳定文件ID、Library版本、文件正文版本、字节数及返回行号见 [design-locators.json](../data/feedback-data/design-locators.json)。只有定位与短摘要，没有搬运私有正文或声称取得未下载原件的字节哈希。

| 文件 | 本批核实版本与关键定位 | 对本线的约束 |
|---|---|---|
| R5正文整合稿 | Library版本8，正文第8版；§6.4 L115–132，§6.4.1 L134–152，§6.5 L160–168，§13.1 L265–269，§15.3 L319–323，§16.1 L361–363 | 同一世界的跨尺度实际后果；按权限与资源办理；事实/说法/认知分开；视图、身份切换和读档不再结算。 |
| 世界模拟技术设计 | Library版本3，正文v0.7；§1–2 L5–53，§5 L106–122，§6 L124–134，§7 L136–140，§13 L285–305 | 原文时地/单位/证据与参数分列；旧档内容锁版；研究/世界/角色/因果四类查询；单写者、稳定身份、恢复幂等。技术方案不能反向改产品确认。 |
| GATE_ONE_EXECUTION | Library版本0，正文“第一关施工与复盘”，未另标语义版本；DATA-01/02/03准确在L27/28/29；三道复核L60–66，四回路L70–73，资料短交接L100–102 | 现有C#内容唯一权威，SQLite可重建；缺源/坏引用/错时地单位要拒绝；未知不当0；静态研究不含本档实时账；资料复核不替QA签完成。 |

合同文件保留较早版本的工程实绩，不拿其中ad0cb1/9fe06d7数字当8a37本轮结果。R5旧有广义自治描述与全球候选的具体范围，在本轮依E最新裁决解释：**东亚以外未实际接触地区仅当年月预设、无自主和反馈；实际接触后同核自治**。这是现行裁决记录，不是本线擅自把实现缺口解释为已有运行。

## 沿既有来源逐条复核

本线没有增加第二套历史真值。以下均引用当前 `Opening.Evidence` 既有source ID；在线复核的卷/篇/作品号、原文限度和缺项见 [source-recheck.json](../data/feedback-data/source-recheck.json)。游戏数值继续来自原C#包，其本批数量状态为合成/未校准。

| 现有来源 | 实际重定位、时地与适用口径 | 允许支持 / 明确不足 |
|---|---|---|
| `chen_jiru_seasonal_credit` | [故宫馆藏作品号故书00035600001](https://digitalarchive.npm.gov.tw/opendata/Pub/Detail/19929?dep=P&mode=full)，《元明书翰》第74册·陈继儒尺牍，馆方释文与基本资料；确县、确年仍未知。 | 有工本季还旧例、灾时建议及田主意愿/余力条件；顾氏义田余额在信中仍待查。不能把建议作实贷、实际救助或本档财政现款；不提供安置床位。没有用文内“三十六/三十八”独立断代。 |
| `ming_huidian_registers` | [卷20·户部七](https://www.shidianguji.com/book/CADAL02088024/chapter/1lddg8fcon7y8)，洪武二十四年册式、二十六年逐岁取勘及招抚外郡人民入籍条；在线转录，原刊叶码本批未校。 | 能支撑分栏、逐级核对及迁住/登记/赋役分离。不能证明松江/南京在1627–1644某年已经办理，不给真实席位/工期/收容粮位，也不授予任意跨辖区征购权。 |
| `grain_carriage` | [《度支奏议》堂稿卷5首篇](https://www.shidianguji.com/book/CADAL02082992/chapter/1lanufgv65fl5)“题辨仪兑始末与民运无涉疏”；末署崇祯二年原历四月初六具题、初九奉旨。仪真与江广官运/回程局部个案，非公历4月或全国商路。 | 可分呈请、授权、钱粮所属、修船与交兑经手。不能把奏请当已成交，不能由旗军钱粮直接给地方私人木铁处分权。网上OCR有缺字，原印本叶码、各项执行结果未知。 |
| `jianghuai_drought` | [Chen等2024研究](https://cp.copernicus.org/articles/20/2287/2024/)，正文1640–1641江淮110县报旱讨论；现代历史重建，2024是论文年。 | 地区/两年统计可限定外部暴露，不可推成每月110县、每县固定减产25%、某区必迁民或必易手。2500bp与水库等仍为合成旋钮。 |
| `jieyang_1641_earthquake` | [漳州史志《地震》](https://zz.fjdsfzw.org.cn/2017-06-06/content_90701.html)，二“邻区辐射及本区强震”第（五），网页记1641-11-26广东揭阳东；2017是网页发布日期。 | 二手重建等级不升一手；诏安/东山/云霄波及分列。模型映射仅岭南内揭阳样区、1641公历11月有限资产暴露。震级/烈度文字不直接换算bp，不外推全岭南，不编设施损率/伤亡。 |

这些材料没有填平逐县逐年财政/人口、实际被救助人数、机构住房/库容和真实办理容量。户、丁、亩、升、斗、钱、两及现代研究县次各有口径，不能直接等同模型people、粮或银单位。登记规范也不能补成已发生的收容。原始/规范文本的在线转录可供机制研究，不等于原手稿或原印本已逐叶校勘。

## 本版可复跑查询的实际结果

[query-results.json](../data/feedback-data/query-results.json) 绑定实际DLL、C#与工具哈希，并保存每个命令、退出码和查询记录。官方CLI的 `--content-pack` 分支只调用 `Geography.Create` 后返回；本批未调用 `Game.Open` 或 `AdvanceTo`。

18开局（1627–1644）从同一C#目录生成：4230条目录、3402条引用、48834项开局输入、12798项关键词；`integrity_check=ok`、外键违规0。派生SQLite大小23470080字节；所有只读查询前后SHA256均为 `1e5989983e8c5f9099c9e1945f359cfcffbb0cdfef5b99e6d70a3f0212dacf2f`。`mode=ro` 的写入尝试被SQLite拒绝。静态索引没有本档账户、SignalPools或Known表，不把这项当作已验证全部角色视图。

- 15个合法查询断言通过：陈继儒无确年不命中1640材料年；会典规范不冒充1640地方已办；仪真1629命中而1640不命中；揭阳1641/secondary命中、1640或primary不命中；岭南绑定可回链揭阳，顺天不回链；中文书名/既有别名命中。合法不存在ID、合法但静态库无实例的runtime_derived等级仍返回空集。
- **仍有两个真实接口缺口：** `--grade not_an_existing_grade` 与未装载 `--year 1700` 都退出0、返回entries=[]，和合法零命中无法区分。反例保留，未修改共享 `tools/world_reference.py`。更早资料支线的修复不能冒充已进入8a37本版。
- 这些是来源/索引查询结果，不能据研究目录可查未来史事就让游戏角色知道未来。本批没有已有世界受众回顾的新增执行凭据，保留DATA-03角色部分待验。

复跑（SDK已安装、离线NuGet；输出只在本线data目录；不把runtime/raw产物提交为另一权威）：

```sh
../dotnet-sdk/dotnet build src/MingMo.Cli/MingMo.Cli.csproj -c Release --artifacts-path data/feedback-data/runtime --configfile NuGet.Config --nologo -v quiet
python -B data/feedback-data/check_data_evidence.py --dotnet ../dotnet-sdk/dotnet --cli data/feedback-data/runtime/bin/MingMo.Cli/release/MingMo.Cli.dll --out data/feedback-data
python -B tools/world_reference.py query data/feedback-data/raw/opening.sqlite --year 1640 --id source/jieyang_1641_earthquake --source-year 1641 --grade secondary
python -B tools/world_reference.py query data/feedback-data/raw/opening.sqlite --year 1640 --id source/chen_jiru_seasonal_credit --source-year 1640
python -B tools/world_reference.py query data/feedback-data/raw/opening.sqlite --year 1700 --id source/ming_huidian_registers
```

资料提交不改变规则指纹；重编CLI若带不同Git描述，应另记DLL哈希，不能拿“同源”冒充字节相等。

## 域外年/月预设→实际接触：无副作用契约与缺口

公共owner已确认：**本批没有域外preset/activation API**。不能把19区报告、`MarketContacts`、已有外交的last_contact字段当接触激活。现行目标见 [范围矩阵](WORLD_GATE_ONE.md#对外覆盖与全球扩图范围矩阵)。下表是可否定错误实现的验收契约；未新增状态机、预设、阈值或模拟逻辑，以下行为全为**待API后的未跑项**。

| 前置与唯一变化 | 必须保留/允许的事实 | 无副作用或失败检查 |
|---|---|---|
| 东亚外尚未实际接触；重复读当年月预设 | 返回稳定地域/条目ID、内容版本、有效年/月、来源/单位/等级及未知状态。按既有发布包有效年月取值，查询本身不换包。 | 不改世界时刻、种子/随机地址、库存/权利、队列、Known或任何主体决策。缺窗/冲突窗/错单位须有明确错误或类型化未知，不能补0、补通路或自动激活。 |
| 跨到下一期仍未接触；只揭地图或送达传闻 | 仍仅读该年月预设；引擎可查不等于角色能读。 | 没有该地区自主订单、结算、决策或对世界反馈；地图/传闻不是接触。不得为检查性能主动运行未接触地区。 |
| 实际贸易/使节等接触发生 | 公共owner定义并核实真实接触依据、发生/送达时点，按当期预设只初始化一次。逻辑上需留preset版本/年月、实际contact basis ID、纳入期与提交来源；具体字段待owner冻结。 | 同事务说明新纳入资产边界；不能当本期产出或无源银，也不能再导入已有在途。已有真实银货关联即已接触；“既已实际结算但仍未接触”须拒绝。接触不保证成交。 |
| 激活后改预设、隐藏地图或重复接触 | 同一无AI核按真实账户/权利/未结义务继续，保存各主体自己可知证据。 | 预设不得覆写实际结果，不能回到未接触或重算此前自主史；重复读/接触不得再加资产、复制人或重收银。 |
| 初始化途中失败/存读重入；查询送达前/后及未收方 | 接触身份、提交/范围纳入和已有在途的恢复语义由唯一World持久化。 | 技术失败回滚；恢复后只纳入一次；角色只见真实已达的许可范围；研究查询不能反向写世界。缺公共API，不能拿本页或假预设驱动器当通过证据。 |

这里不设激活距离、贸易额、频率、地区数或日历承诺。年/月预设若由新资料更新，须沿现有内容发布/旧档规则明确迁移；本线不推断可以给进行中的档热换参数。外部预设读取、一次激活、资产范围纳入和角色视图的真实同档正负对照仍是接合缺口。
