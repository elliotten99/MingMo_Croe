# Issue #2 工坊原型验收记录

本批以 draft PR #4 的 `6b29ed7b335db1e50975a3cd6fe945aa54ec439a` 为底座，分支 `agent/issue2-prototype`。本地浏览器验收脚本所在提交为 `e972b8125fdfaeadc8f4a6cd0c2668c30908c553`。本批的世界调用契约由原型会话负责人独占，集成人负责两种入口及交付。改动范围为 `prototype/`、`tests/test_prototype.py`、`tests/browser_prototype.py`、`tools/build_prototype.py`、`docs/prototype/`、`evidence/prototype/`。底座代码与 PR #4 逐文件一致。

## 交付构建

`MingMo-Issue2-Workshop-Prototype.zip`，5,815,416 字节。SHA-256 为 `84096e3993013bf91432f25abf0ea9a6727969d144f3ed290a5b65e6fca54954`。验收使用这个 ZIP 的实际解压目录。顶层 `index.html` 供静态 HTTP 预览，`start-workshop.cmd` 启动本机 Python 入口。两者执行相同的 `GameSession` 与 `mingmo_core.World`。实测 Chromium 158，静态包使用 Pyodide 0.27.7。回环服务只在验收期间运行。

## 重现

```sh
python -B -m unittest discover -s tests -v
python -B tools/build_prototype.py path/to/pyodide-0.27.7.tgz build.zip
```

解压后在该目录分别运行下列两个预览命令。然后回到有 Playwright 与 Chromium 的开发环境，在仓库根目录运行两条浏览器验收命令。可用 `--chromium` 指定开发机的 Chromium 路径。

```sh
python -B -m http.server 8765 --bind 127.0.0.1
python -B -m prototype.server --port 8766
```

```sh
python -B tests/browser_prototype.py --static --base-url http://127.0.0.1:8765 --output-dir static
python -B tests/browser_prototype.py --base-url http://127.0.0.1:8766 --output-dir api
```

## 实测结果

- 基线 45 项加原型 9 项，共 54 项通过。两种入口各完成 12 局浏览器点击（工况 × 首手 × 买方用途），两组逐局结果一致。每组有 4 张桌面截图。两组记录的外部主机数与页面异常数均为零。
- 按“请帮工／取料／照旧”的顺序，甲产出 2／1／1 件，乙产出 1／2／1 件。短交 1 件时，单件可用的买家确认 1 件，须齐套的买家确认 0 件。第 6 日送达，样件买家按已登记的安排于第 7 日决定，工坊到第 9 日才见回信。
- 帮工途中存档并读回，继续推进得到相同回信。HTTP 原样重送同一步等待后，服务返回的会话与日数一致。静态入口另以 390 × 844 的触屏视口在第 1 日存档、整页刷新、读回第 1 日、再走至第 3 日；页面宽度为 390 像素。
- 第 9 日回信后可选择留料，或实际从西县再调一份料。后者第 12 日进作坊；已经确认的收数与旧单欠数保持原值。备料权限与首手取料分开登记，帮工工约由本人事先签下。
- `evidence/prototype/` 内有单测日志和两种入口的逐局 JSON；单独交付的证据 ZIP 另有 9 张实际截图。全部结果来自云端软件验收。待 Pico 在独立 OMG 预览工作区记录真人操作，重点观察玩家根据哪些线索选首手，何时知道买方决定，如何理解下一手对库存和旧单的作用。
