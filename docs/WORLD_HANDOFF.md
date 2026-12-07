# 七区无 AI 共享世界 · 命令行运行包

> 历史交付：本页只适用于七区 Python 参考包。新开发请从[当前 C# 基线](STATUS.md)及[启动说明](../README.md)进入。

使用 Python 3.12，将此 ZIP 解压到一个新目录。在该目录内运行下列命令；Windows 可用 `py -3.12` 代替 `python`。运行包无需网络、LLM、图形引擎或第三方依赖。

| 要核对的内容 | 命令 |
|---|---|
| 无人干预的第 90 日 | `python MingMo-World.pyz --day 90` |
| 正常年景与当期实际收支 | `python MingMo-World.pyz --seed 7 --no-shock --day 360` |
| 同种子关闭实物走廊 | `python MingMo-World.pyz --seed 7 --no-shock --close-corridor central_plains xian --day 360` |
| 从所附种子 1 的第 33 日实际存档继续 | `python MingMo-World.pyz --load day33-seed1.json --day 360` |
| 只看当事人收到的消息 | `python MingMo-World.pyz --day 11 --actor household:xian:weaver` |
| 核对谁可以写司法事实 | `python MingMo-World.pyz --day 11 --domain justice` |
| 核对数据来源、版本与未核实信息 | `python MingMo-World.pyz --day 0 --provenance` |
| 只查西安开局参数的出处及适用地年 | `python MingMo-World.pyz --day 0 --sources-for region/xian/` |
| 准确区分未知税率与实际为零 | `python MingMo-World.pyz --day 0 --sources-for historical/xian.historical_tax_rate` |
| 另存一个完整开局 | `python MingMo-World.pyz --seed 7 --day 55 --save my-world.json` |

第二版新增了具名迁居、预算提议、地方办理与外势政策，见 `continuation.md`。第一版存档仍按原机制推进。

普通输出是开发查账视角。角色查询只显示已经送到该角色的内容。两种查询均为只读。完整断点含地区实账、内容包、待办、交易与报告在途、域状态、履约及个人见闻。相同版本和有效输入可以从断点继续；旧档不会静默改用另一套内容。

阅读 `domains.md` 可区分正式维度、已执行行为和未接入的深度。复验原始输出位于 `evidence/`。七区人口、粮、银、路线、自然过程、风俗和制度数值均为合成开局。样件中的两种习俗不能据作明末各地民俗断言。该包用于无界面的工程验收；完整史实剧本、全国细地理、独立战略反馈和细粒度社会玩法另行验收。
