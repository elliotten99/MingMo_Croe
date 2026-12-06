# MingMo_Croe

《崇祯》的无 AI 世界模拟核心。当前只有可执行货运夹具，不是完整引擎，也不锁定正式游戏引擎。

## 本地运行

使用 Python 3.12。在仓库根目录运行（Windows 可用 `py -3.12` 代替 `python`）：

```sh
python -m mingmo_core
python -m unittest discover -s tests -v
```

仅标准库，不需要 API Key、网络、模型或第三方依赖。示例将 5 单位货从西地延时运至东地；结算后西地 7、东地 5。

并行开发先读 [AGENTS.md](AGENTS.md) 和 [协作手册](docs/CONTRIBUTING.md)；[当前工程约束](docs/CORE_SCOPE.md) 只收开发所需摘要，不替代私有完整设计。
