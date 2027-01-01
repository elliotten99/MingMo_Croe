# 地理志文本摘录字段

四个模块仅依赖 Python 3.9 及以上版本的标准库。调用方提供原文，模块返回待核的文字片段。每行代表原文中的一次出现。同名条目可以有多行，未命中也不能据此判定原书没有记载。

在仓库根目录运行以下示例。示例使用虚构文字。

```python
from tools.ming_admin.map_text import nature

units = {"example": "西有玄檀山。"}
for unit_id, start, end, label, marker, bearing in nature.extract(units):
    assert units[unit_id][start:end] == label
    print(unit_id, label, marker, bearing)
```

四个模块均调用 `extract(units)`，输入为按原始单位标识索引的字典 `dict[str, str]`。请保留原字形、空格和标点。返回的元组列表共有五个基础字段，只有 `nature` 在末尾附加第六个字段 `bearing`。

| 模块 | 第四项 `label` | 第五项 `marker` | 限制 |
|---|---|---|---|
| `locations` | 条头位置用语 | 位置类别 | 同一批中正文完全相同的条目跳过。请整批传入，并核对条头与单位名 |
| `names` | 条头沿革中出现的名称 | 名称前的引导词 | 不补省略的字，不推定生效年月 |
| `nature` | 山川等名称 | 原词末字 | `bearing` 只保留紧邻的方位词，缺失时为空串 |
| `waters` | 水系记载短语 | 源出、经流或汇入等原词 | 未明示的主语保持缺失，不据短语连线 |

前三项为 `unit_id`、`start`、`end`。偏移量从零起，按 Python 字符串的 Unicode 码点计数，包含起点、排除终点。用 `units[unit_id][start:end]` 核对原词。来源卷次、版本及核对结论由调用方按原始标识保留。

位置类别包括相对方位 `relative_direction`、附郭或倚治用语 `attached_seat`、明示治所用语 `explicit_seat` 和城内位置 `inside_city`。各类摘录可重叠，不据此认定唯一地点、治所坐标、隶属期间或边界。
