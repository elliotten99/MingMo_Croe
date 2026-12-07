# 七区联合运行实测

运行基线为 PR #4 的 `6b29ed7b335db1e50975a3cd6fe945aa54ec439a`。联调对应的本地集成提交为 `db5899c9236cabdbd67ade39def5c44e3315af0b`。此后发行工具给包内存档的 JSON 键排序，解压后复验相同世界结果。私有设计的正式版本见 Issue #6。

| 实际命令（Python 3.12.16） | 可复核结果 |
|---|---|
| `python -B -m unittest discover -s tests -v` | 111 项通过。包括持权写入、故障回滚、跨进程重载、扩域隔离与角色知悉。逐项结果见 [final-tests.log](../evidence/global/final-tests.log)。 |
| `python -B -m mingmo_core.joint_evidence --days 720 --seeds 0 1 2 --pretty` | 14 组，每组 720 日，合计 85.27 秒。第 30、60、90、180、360、720 日逐项重算人口、粮、银、水的收支差额，全部为零。每组有真实在途记录，整段、分段及第 11 日存读终态哈希一致。 |
| 用 PR #5 的测试调用本集成树的底座，运行 `unittest discover` | 9 项旧原型兼容测试通过。[逐项结果](../evidence/global/prototype-compatibility.log) |
| `python -B -m tools.package_world ../global-release/MingMo-Global-World.zip --report ../global-release/joint-run.json` | 连续两次产生相同 ZIP。解压程序从第 33 日存档推进至 90 日，与同种子新开局及源码执行输出逐字节一致。运行包 121,210 字节，SHA-256 为 `d7b0bb65899e1920d98a8da3b0cc38b33b440fc18f074cb1d9790326cbdb8f8d`。 |

种子 0 的压力开局中，西安第 50 日呈报缺口 17，中央第 53 日收到后拨银 8，第 57 日西安实收，第 60 日用 6 银向中原订粮，第 80 日收到 6 粮。关闭拨赈后同笔交易消失。另在相同开局双向关闭中原—西安走廊，辽东第 180 日当地居民由 124 变为 126，第 170 日的一笔辽东外迁不再发生。数字均为合成单位。

[逐组摘要](../evidence/global/summary.json) 附各次开局、文件大小、目录身份和存档哈希。详细原始报告在离线包的 `evidence/joint-run.json`，SHA-256 为 `d0352bf00eb05aeb3bea0739a1a0585f6a8958eac32f92550dea1c054c22388a`。现有 8 项历史材料约束规则适用范围。开局数值与 27 项原生运行参数均保留合成标识，来源缺项保留未知。

[十二维覆盖及四条反馈](DOMAIN_COVERAGE.md) 给出各维的持权者、可观察后果和未接深度。其中特定赈济、迁居、商路及地方回执已有反事实对照。扩大的税基、组织间的劳务议价、持续调整的中央政策与独立战略反馈仍待验证。
