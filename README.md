# MingMo Core

「崇祯／明末」是开发代号。正式无 AI 世界由纯 C# 程序集 `MingMo.Core` 推进。命令行、独立验收和 Unity 可用源码共享同一套规则与存档契约。默认开局使用全域聚合结算，玩家、模型与具名执行器均关闭。

```sh
dotnet run -c Release --project src/MingMo.Cli -- --seed 0 --day 720
dotnet run -c Release --project src/MingMo.Cli -- --seed 7 --day 359 --save world.mms
dotnet run -c Release --project src/MingMo.Cli -- --load world.mms --day 720
dotnet run -c Release --project tests/MingMo.Tests
```

.NET 8 SDK 可构建和运行控制台。核心目标为 .NET Standard 2.1、C# 8，无附加 NuGet 包。`--actor polity:ming` 查机构已经收到的统计；`--audit` 是开发者全账查询。`--close-corridor xian central_plains` 用于同种子断路对照，`--historical-pressure` 可另开历史时窗内的物理压力。

[普通与跨年实跑结果](docs/MANAGED_RESULT.md) · [宏观覆盖、时序与权属](docs/MACRO_WORLD.md) · [C# 迁移和验收边界](docs/MANAGED_WORLD.md) · [协作约定](AGENTS.md)

已发 Python 版仍可用 `python -B -m mingmo_core --edition 2` 复跑。其原存档维持原规则。C# 诊断命令 `--inspect-legacy tests/MingMo.Tests/fixtures/pr7-day33.json` 能独立读出期初七区版第 33 日的持有人与在途。

[全域产权、信用、产业与地方执行的复验入口](docs/DEPTH_WORLD.md)
