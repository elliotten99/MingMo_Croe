# 明末世界的 Unity 工程入口

使用 Unity **6000.0.85f2**（修订 `b028303d8e7d`）、.NET 8 SDK 和 Python 3.10+。打开的是本目录 `unity/`。Player 是独立的世界回放验证入口，场景为空。游戏内容沿 Issue #9 开发。

首次打开前，以及切换核心提交后，关闭 Unity 并从仓库根目录运行：

```sh
python unity/world_smoke.py
```

脚本核对现有规则指纹，从当前 checkout 的 `src/MingMo.Core` 编译 **netstandard2.1** DLL，将其和核心的链接保留配置写入已忽略的 `unity/Assets/GeneratedCore/`。然后在 Unity Hub 添加本目录。Editor 中可从 **MingMo → Run World Replay Smoke** 调用空场景使用的同一回放验证；再次运行前将上次的 `unity/SmokeOutput/editor` 移至他处，以便保留原回执。Unity 包清单没有项目包依赖，准备步骤不使用模型或项目专用在线服务。

## 独立 Player 的存档往返

每个后端从同一提交的独立干净 checkout 执行。Editor 入口先核对签入的 Unity、核心与 CLI 输入，编译和实跑均使用记录的起始提交。确保已安装对应平台的 Unity Build Support。Windows IL2CPP 还需要受 Unity 支持的 MSVC 和 Windows SDK。以下示例把构建和回执留在同一隔离工程的已忽略目录；编辑器路径按实际安装位置替换。

```powershell
python unity/world_smoke.py --editor "$UnityEditor" --backend Mono --output unity/SmokeOutput/Mono
python unity/world_smoke.py --editor "$UnityEditor" --backend IL2CPP --output unity/SmokeOutput/IL2CPP
```

Linux 使用同样的参数和本机 Editor 路径。脚本以 Editor 目标平台构建独立 Player，并实际运行它。固定种子 7，第 359 日 CLI 档由 Player 读到第 720 日；Player 生成的第 359 日档再由 CLI 恢复到第 720 日。检查规则指纹、后端、终态哈希和存档字节，Editor 和 Player 均退出 0 才生成 `verification.json`，并保留 `editor.log`、`editor-receipt.txt`（实读 API 档和后端）与 `player.log`。构建会选择指定后端，Unity 首次打开可能补写默认项目设置；同步验证只提交本工程的版本化文件。

[Unity 6000.0.85f2](https://unity.com/releases/editor/whats-new/6000.0.85f2) · [Unity 的链接器配置](https://docs.unity3d.com/6000.0/Documentation/Manual/managed-code-stripping-xml-formatting.html)
