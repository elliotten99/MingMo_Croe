# 明代政区与今地参考点

政区名称、隶属与卷次取自[《明史》地理志卷四十至四十六](https://zh.wikisource.org/wiki/明史/卷40)的汇编资料。各行附维基文库对应卷链接，只摘录结构化事实。记录跨洪武至崇祯，无法据此判定某年同时存在的政区。15 个省级根为派生连接节点，卷次仅指向相关篇章。

## 两表关联

- `ming_admin_units.csv` 含 1,993 个原书单位及 15 个根。用 `unit_id` 关联两表，`parent_unit_id` 指向直接上级，根的上级留空。保留原包名称、路径和层级，`kind` 为建制类型，`admin_level` 区别直隶州、属州等。
- `coordinate_status` 区分保留参考点（retained，805）、未匹配（unmatched，899）、歧义（ambiguous，262）、搁置 OpenStreetMap/Nominatim 坐标（osm_withheld，27）及派生根（not_applicable，15）。未引入 CHGIS，未用交叉 ID 替代坐标来源。
- `ming_admin_reference_points.csv` 按单位保留 WGS84 十进制度纬度、经度原值。805 条关联对应 745 个不同来源记录，多个单位可共享今地点。今地参考点不证明古治所、疆界、控制权、路线或驿程。
- `match_confidence` 只评价今地匹配。原资料标记“历史治所待核”的 176 条记为 `historical_seat_review=1`，其中 16 条今地匹配为 high。两表的 `priority_review=1` 标出 24 条府州优先复核项。标志为 0 仅表示原资料未列入该项。

## 坐标来源与加工

- [GeoNames](https://www.geonames.org/) 提供 728 条关联，按原资料记录为 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)。保留记录 ID、原链接和署名。
- [Wikidata](https://www.wikidata.org/) 结构化坐标提供 77 条关联，按原资料记录为 [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/)。逐行附 QID 与 P625 链接。

本次仅筛选、关联和拆表，保留坐标字符串。来源与许可按原资料逐项核对，未在线复查链接及权利状态。两表均为 UTF-8 CSV。资料快照日期为 2026-12-30，输入 ZIP 的 SHA-256 为 `0396f354b28a1246534602f52c4e78450b63af9400f8da2b281dafaeca8487ba`。
