# MingMo Core

「崇祯／明末」是开发代号。正式无 AI 世界由纯 C# 程序集 `MingMo.Core` 推进。命令行、独立验收和 Unity 可用源码共享同一套规则与存档契约。默认开局使用全域聚合结算，玩家、模型与具名执行器均关闭。

**第一次进入仓库：**从 `main` 开工，先读[项目文档导航](docs/PROJECT_INDEX.md)、[工程基线与证据索引](docs/STATUS.md)和[协作约定](AGENTS.md)。当前主线已合入 [C# 工程基线 #12](https://github.com/elliotten99/MingMo_Croe/pull/12)，不是第一关验收通过，也不是可玩版。后续候选、负责人与实测更新统一查 [Issue #9](https://github.com/elliotten99/MingMo_Croe/issues/9)。

```sh
dotnet run -c Release --project src/MingMo.Cli -- --seed 0 --day 720
dotnet run -c Release --project src/MingMo.Cli -- --seed 7 --day 359 --save world.mms
dotnet run -c Release --project src/MingMo.Cli -- --load world.mms --day 720
dotnet run -c Release --project tests/MingMo.Tests
```

.NET 8 SDK 可构建和运行控制台。核心目标为 .NET Standard 2.1、C# 8，无附加 NuGet 包。`--actor polity:ming` 查机构已经收到的统计；`--audit` 是开发者全账查询。`--close-corridor xian central_plains` 用于同种子断路对照，`--historical-pressure` 可另开历史时窗内的物理压力。

[工程约束与实现边界](docs/CORE_SCOPE.md) · [宏观结算与权属](docs/MACRO_WORLD.md) · [七线施工](docs/GATE_ONE_EXECUTION.md) · [历史验收快照](docs/WORLD_GATE_ONE.md)

已发 Python 版仍可用 `python -B -m mingmo_core --edition 2` 复跑。其原存档维持原规则。C# 诊断命令 `--inspect-legacy tests/MingMo.Tests/fixtures/pr7-day33.json` 能独立读出期初七区版第 33 日的持有人与在途。

[全域产权、信用、产业与地方执行的复验入口](docs/DEPTH_WORLD.md)


## 逐期盘面与史料查询

`--trajectory` 导出冻结的地区期末账、已结流转、政策与已送达报告。`--actor region:sichuan --recall-month 8 --topic trade_paid` 只取该地区截至模型第 8 月已收到的真实回款记录。开发者全账、角色当前所知和历史研究各有各自的命令入口。

```sh
dotnet build -c Release src/MingMo.Cli
python tools/world_reference.py build --cli src/MingMo.Cli/bin/Release/net8.0/MingMo.Cli.dll --output opening.sqlite
python tools/world_reference.py query opening.sqlite --year 1640 --term 黄册
python tools/world_reference.py query opening.sqlite --year 1640 --collection configuration --id parameter/aggregate_opening
python tests/MingMo.Tests/verify_reference.py --cli src/MingMo.Cli/bin/Release/net8.0/MingMo.Cli.dll
```

SQLite 从 C# 内容包派生，可离线重建。`--year` 选择开局版本，`--source-year` 按材料所涵盖的已知年代过滤。资料未载年代时，该字段保留空值。
