# MingMo_Croe

「崇祯／明末」是开发代号。本仓库的无 AI 世界以七个互相往来的合成区域开局，按人口生计、季节产耗、跨区交易与迁居、财政和延迟信息自主推进。

## 本地运行

使用 Python 3.12。在仓库根目录运行（Windows 可用 `py -3.12` 代替 `python`）：

```sh
python -m mingmo_core
python -m mingmo_core --day 55 --save world.json
python -m mingmo_core --load world.json --day 180
python -m unittest discover -s tests -v
```

Python 标准库即可离线运行。默认输出第 90 日的七区实账。可按说明复验普通年景、局部旱压、同旱压下关闭拨赈的分叉，以及跨年存读。[全域开局与复验](docs/AGGREGATE_WORLD.md)

并行开发先读 [AGENTS.md](AGENTS.md) 和 [协作手册](docs/CONTRIBUTING.md)；[当前工程约束](docs/CORE_SCOPE.md) 只收开发所需摘要，不替代私有完整设计。
