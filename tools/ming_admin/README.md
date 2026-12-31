# 州府地理与正式世界

[原表及授权范围](20261230/SOURCES.md)　·　[年段证据](periods.csv)　·　[World 查询实现](../../src/MingMo.Geography/WorldAdministration.cs)

## 查询

从仓库根目录构建 Release CLI。命令中的 0 是自开局起的第 0 秒。载档回看时，指定的秒须已到达。

```sh
dotnet build -c Release src/MingMo.Cli
cli=src/MingMo.Cli/bin/Release/net8.0/MingMo.Cli.dll
dotnet "$cli" --whole --start-year 1627 --admin 0 苏州府
dotnet "$cli" --whole --start-year 1627 --admin 0 children:南京/蘇州府
dotnet "$cli" --whole --start-year 1627 --admin 0 parent:河源
dotnet "$cli" --whole --start-year 1627 --admin 0 effective-parent:河源
dotnet "$cli" --whole --start-year 1635 --admin 0 effective-parent:河源
dotnet "$cli" --whole --start-year 1644 --admin 0 status:inferred
```

纯 C# 调用方引用 [MingMo.Geography](../../src/MingMo.Geography/MingMo.Geography.csproj) 和原有 Core，导入 `MingMo.Core.Spatial`。由 `Game.OpenWorld` 或 `Game.Restore` 获得同一 `World` 实例后调用以下扩展方法。

| 入口 | 含义 |
|---|---|
| `world.ReadAdministrativeMap()` / `--map` | 在原有地图副本上增加当前时点的行政索引 |
| `world.ReadAdministrativeHistory(asOf, names)` / `--place-history 秒` | 对照指定秒的原始地点史、法统、实控和征收期。可选的 `PlaceNames` 用于观察者地名注释 |
| `world.ReadAdministration(asOf, query, names)` / `--admin 秒 查询式` | 返回筛选命中的单位和 `administration` 表头。表头的状态计数针对全表，`matches` 才是本次命中数 |

原 `World.ReadWorldMap` 和 `ReadPlaceHistory` 仍可独立调用。三个扩展方法只接受正式连续时钟，使用该世界的历法和已到达的时点，不要求调用者另传开局年份。地图点和结算区的 `Refs` 追加 `admin/` 键，使用前按前缀筛选。原来的 `site/`、`region/`、`term/` 引用保持原义。观察不开放人物知识，不提交世界事实，不增账户、道路、运力或控制权。跨版读档仍执行原生配置与状态校验，行政数据的三个摘要另列在查询表头。

- `mingshi.dili.40.0240`、`admin/mingshi.dili.40.0240`、`南京/蘇州府` 均定位同一单位。路径使用原表字形。重名不去重，例如 `通州` 对应京师和南京两条路径。裸名合并原表名、地点现名和曾用名。四个重点府可用正式区名苏州府、松江府、西安府、顺天府。没有全表繁简转换。
- `site/tongzhou` 借原站点的顺天分组消歧。`region/suzhou` 返回整个工程组中有文本关联的单位。区域与行政隶属独立，例如耀州可关联西北边区站点，原书路径仍在西安府下。裸区域名“两广”不指广州府。
- `level:府`、`level:直隶州`、`level:属州`、`level:县`、`level:特殊建制`、`level:省级` 按汇编类型筛选。15 个根连接两京十三司。另有 162 府、28 直隶州、232 属州、1,173 县和 398 项特殊建制，包括 6 个上级为特殊建制的属州。
- `parent:` 与 `children:` 查询汇编的直接关系，对应单位的 `Text.source_parent` 与 `Refs`。`effective-parent:` 和 `effective-children:` 只循 `Text.effective_parent`。四种关系操作都要求输入唯一，遇同名请用原路径或 ID。有效上级改变时 `Text.path` 仍是来源索引。没有可用关系时返回空集合。
- `status:` 可取 `derived_root`（派生根）、`inferred`（在该年可采用的名义隶属推定）、`historical_only`（仅历史参考）、`pending`（待核）。未收录、期限外和证据冲突均不填当期上级。无命中不证明历史上不存在。

## 证据与时间边界

`periods.csv` 每行记录单位、该段上级、状态、首尾公历年、版本、定位及理由。首尾年均包含。主证使用[固定版地理志卷四十至四十六](../atlas/volumes.csv)的沿革和编次。依据中提及的兵事另见《明史》[卷二十三](https://zh.wikisource.org/w/index.php?oldid=14172317)、[卷二十四](https://zh.wikisource.org/w/index.php?oldid=14172340)和[卷三百九](https://zh.wikisource.org/w/index.php?oldid=14172507)。兵事只用来收窄可推定年段，不能据此写入演化中的政权或实际征收人。个别属地兵事只提示局部风险，不能自动改变上级名义隶属，也不能据此认定全境受控。编次推定没有逐年独证。推定截止年也不表示建制当年撤销。

按 `ReadWorldTime` 的公历日和完整日差回推查询日期。1627 至 1643 各开局从 1 月 1 日起，1644 从 12 月 1 日起。对年内新置、改隶、复置等事件，缺少精确公历日期时保守排除变更年和次年。共 133 个单位有可用年段，覆盖两京府州、西安府六州、十三司代表，共 1,711 个单位年。当前各开局中 1627 年采用 126 条，1640 年 79 条，1644 年 12 月暂无可用年段。后者及以后不沿用前期推定。

- 河源、和平在 1632 年及以前隶惠州府，1633、1634 年留空，1635 至 1643 年推定隶连平州。永平府及滦州有两段分开的区间。
- 永宁宣抚司天启三年已废。九姓长官司按明确改隶记录另接泸州，太平长官司不自动跟随。
- 云州 `mingshi.dili.46.1784` 在汇编中列直隶州，卷四十六顺宁府及云州条提示改隶。待补核原始层级和沿革。现有 28 个直隶州均可按来源查，27 个有年段。

[图册地点](../atlas/sites.csv)的卷次和检索词可直接对上同卷唯一名称，另有六个卷四十方位词条及顺天通州的明确对照。共关联 94 个地点、15 个工程区，未关联的区也保留结算。图册文本指向与今地坐标互不推导。805 条今地关联共用 745 个来源记录，按原值保留 WGS84 经纬度字符串、记录 ID、来源、许可和今地置信度。未匹配、歧义、搁置 OSM、派生根都没有坐标。176 条治所待核标志中包括 16 条今地高置信，复核标志为 0 也不证明古治所。严禁据今地换算驿程或填补边界。

## 复跑

```sh
python -B tools/ming_admin/check.py
python -B -m unittest discover -s tests -p test_ming_admin.py
dotnet run -c Release --project tests/MingMo.GeographyChecks
python -B tools/core_check.py core
```

构建时嵌入两份批准的 CSV 和年段表，运行时无需 Python、数据库、网络或当前目录。输入限定 UTF-8 无引号平表，换行归一为 LF 后对两表核 SHA-256。导入使用原始 ID，禁止依行号重编。来源更新须复核版本、同名、期间、父链和例外关联。

跨版对照先在独立目录构建固定基线 `af58744defab4fd5b13ac0c7d766e20bb3945960` 与候选 Release CLI。指定 `BASE_CLI`、`NEW_CLI` 为两份 DLL 的路径，`CONTROL`、`RESULT` 为仓库外不同的新目录。存档和完整原账留在本机。

```sh
python -B tools/ming_admin/check_saves.py "$BASE_CLI" "$CONTROL"
python -B tools/ming_admin/check_saves.py "$NEW_CLI" "$CONTROL" --check "$RESULT"
```

可在两次运行都加 `--mode plain`、`whole`、`legacy` 或 `years` 选单组。对比原图与地点史时仅移除新增行政行、表头和新增引用，保留其余原字段逐项比较。另核日内秒、年界、实物交割、回款、迁入和完整存档。该组只覆盖指定版本和样本。
