# 地区经营产物与成熟期公共收支复跑

私有基线的生产提交为 `2be8f033f5f5efa505304c97fb396a774f72c4cc`，规则标识以 `25d7c079` 开头。归属候选的生产提交为 `6c290304dc03d1d0ea83bed4c3564fccda3bddcc`，完整规则标识为 `240d40e8b8009c27f72ebf8ce25a16cf62926f8f352646f7f5604dd4bda8a75a`。实验在原来的 C# World 上记录已付工时对应的棉耗、产物、持货账户及可核的直接成本。纱布销售、机户产权和利润须有各自的实据。

以下命令在源码根目录运行，要求 .NET 8、Python 3.11 或更高版本。输出目录须为新目录。

```bash
sdk="$(command -v dotnet)"
out="$(mktemp -d)"
"$sdk" build src/MingMo.Cli -c Release --artifacts-path "$out/build" -p:DebugType=None -p:ContinuousIntegrationBuild=true
"$sdk" build tests/MingMo.IntakeFinanceChecks -c Release --artifacts-path "$out/build" -p:DebugType=None -p:ContinuousIntegrationBuild=true
cli="$out/build/bin/MingMo.Cli/release/MingMo.Cli.dll"
reader="$out/build/bin/MingMo.IntakeFinanceChecks/release/MingMo.IntakeFinanceChecks.dll"
rules="$(python -B tools/core_identity.py)"
python -B tests/MingMo.IntakeFinanceChecks/run_opening_reception.py --dotnet "$sdk" --cli "$cli" --rules "$rules" --year 1644 --seed 0 --scenario ordinary --months 144 --production-attribution --transport-known-qualifications --out "$out/ordinary"
python -B tests/MingMo.MatureBilateralChecks/settled_control.py "$out/ordinary" --rules "$rules" --since 49 > "$out/ordinary/mature_control.json"
python -B tests/MingMo.IntakeFinanceChecks/read_earned_livelihood.py "$out/work.json" "$out/ordinary"
python -B tests/MingMo.MatureBilateralChecks/replay_cabinet_report_cut.py --sdk "$sdk" --cli "$cli" --inspector "$reader" --normal "$out/ordinary" --month 72 --output "$out/cabinet-cut"
"$sdk" run -c Release --project tests/MingMo.PrivatePayChecks -- --earned
```

普通成熟期开局另跑 1644 年种子 29、144 个月。三个环境对照用 1640 年种子 0，场景分别为 `ordinary`、`pressure` 和 `buffer`，各跑 72 个月。归属开关隐含经营收入、私营雇佣开关，默认入口的原行为保留。

两个普通成熟档的江淮均在第 7、12、18 月各付一班工资。第 7、18 月各可核棉料和工资 2 银，第 12 月只核得工资 1 银。各档第 49–144 月均有 3 人实到，未出现新的有薪纺班，工群购粮实付为零。港商实际再投资和亏损另依本户的采购、实售和已入账净差核定。

第 72 月的反事实从已有待收报告中取当期有预算、席位且无已知共同利害的一例。直跑和续档按完整原生存档哈希核对。留置支只扣该报告，再按每笔实际出发时的两端实控核税、赈和公共投资。期间的普通交易和私人司法回款另列。地方代理与迁入接纳的分线证据带各自规则标识，不能移作另一版本或 Unity Player 的验收。

1640 年普通档另可用同一命令，把原世界改为该档并加 `--month 6 --basis settled-tax`。按发运时两端实控核得辽东向明廷实解 8 银，明廷向辽东赈银 2。只扣第 6 月税款已入库的回报，第 8 月仍可据第 5 月的真实回报授权 2 银，第 9 月两支均实到。两支续到第 72 月，实际交割、地区账和公私银余额逐月相同。第 49–72 月没有续成跨实控公共实收。

非棉对照可从交付包解出的五条原轨复算：

```bash
python -B evidence/economy-noncotton-custody/readback.py "$packet/worlds"
```

1644 种子 0 的南京从木、矿、铁具零库存起，在当地实际生产并持有修材。M138 发木 1 与铁具 1，M139 江淮收到，M140 南京地区账户实收 3 银。产物进地区仓时缺少生产私户和本套材料的可核银本。相邻地块的经营权或产权证据不足以把这 3 银列成某一私户的利润。地方临代、迁入收件的单断使用冻结的 25d7 原档，私有交付包保留原档及其验算器。
