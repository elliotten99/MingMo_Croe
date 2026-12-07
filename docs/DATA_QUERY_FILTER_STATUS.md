# DATA查询：非法等级与未装载开局的区别

Issue #9，资料线 `agent/feedback-data`，前一固定资料提交 `7b2624ebc88f6b970503b656ada9fca39f3144a1`。本增量仅改只读 `tools/world_reference.py` 和定点Python测试，附查询回执；没有改C#、World、数据库结构、历史时窗或数值。前一提交记录的两个旧缺口及其原始回执不倒改。

## 现行结果协议

原有调用方式与JSON字段 `view/collection/opening_year/entries` 保留；没有新增CSV格式或更改其他导出程序。

| 查询 | 退出码 | `query_status` | 回执 |
|---|---|---|---|
| 已装载开局，有符合全部条件的词条 | 0 | `matched` | 原有 `entries` 列表及词条字段不变。 |
| 已装载开局，合法条件无命中 | 0 | `no_match` | 保持 `entries=[]`；不是输入错误。 |
| 合法整数年份，但此库没有装载该开局 | 0 | `opening_version_not_loaded` | 为兼容原有合法空集保留 `entries=[]`，另给实际 `loaded_opening_years`；不冒称已覆盖，也不改成非法历史年代。 |
| `--grade` 不属于现行七类（含显式空串） | 2 | `invalid_filter` | UTF-8 JSON：`error=invalid_evidence_grade`、可读message及 `allowed_grades`；不再伪装零命中。 |

证据等级沿现行C#已声明的七类：`primary, secondary, inferred, model_parameter, synthetic, unverified, runtime_derived`。是否合法不取决于当前数据库有没有这个等级的行：例如静态库没有runtime_derived词条仍是合法空集。大小写或中文别名未另定；`Primary`、`一级`不会被悄悄转换。

`--year` 选择装载的开局版本；`--source-year` 独立过滤材料原始时期。二者没有新的大小关系约束。1640开局库可检1629材料；1627开局库也可在研究接口查到1641史源。研究可查不授予游戏角色未来资料。无确年的陈继儒尺牍保留NULL和unknown，既不命中1640也不命中0。模型参数、synthetic、unverified与runtime_derived不被默认materials集合冒充史料；configuration/all原有语义不变。

## 实测与复跑

已先读现有 `tests/MingMo.Tests/verify_reference.py`、README和打包查询示例。现行工具只有JSON查询，未发现本工具的CSV分支；不对其他程序的空CSV作改变。本次8个定点测试覆盖全部七级合法性、非法/空等级、CP1252环境下UTF-8错误JSON、未装载与零命中、未知日期、早于/晚于开局的材料窗、非历史集合、中文关键词和地区回链；每个查询前后SQLite字节散列相同。

```sh
python -B tests/MingMo.Tests/test_world_reference_query.py -v
```

另在前一提交真实导出的18开局库上跑12组CLI调用，见 [query-filter-fix.json](../data/feedback-data/query-filter-fix.json)。非法grade退出2；1700未装载退出0并带明确状态；合法空集仍退出0。查询前后SHA256均为 `1e5989983e8c5f9099c9e1945f359cfcffbb0cdfef5b99e6d70a3f0212dacf2f`。没有新编译或推进World。

示例（派生库若不存在，先按上一资料说明由同一C#目录重建；不要用猜测数值填库）：

```sh
python -B tools/world_reference.py query data/feedback-data/raw/opening.sqlite --year 1640 --grade not_an_existing_grade --term 大明会典
# rc=2; error=invalid_evidence_grade; query_status=invalid_filter
python -B tools/world_reference.py query data/feedback-data/raw/opening.sqlite --year 1700 --id source/ming_huidian_registers
# rc=0; entries=[]; query_status=opening_version_not_loaded; loaded_opening_years=[1627,...,1644]
python -B tools/world_reference.py query data/feedback-data/raw/opening.sqlite --year 1640 --id source/chen_jiru_seasonal_credit --source-year 1640
# rc=0; entries=[]; query_status=no_match
python -B tools/world_reference.py query data/feedback-data/raw/opening.sqlite --year 1627 --id source/jieyang_1641_earthquake --source-year 1641
# rc=0; query_status=matched; source_from/source_to仍为1641，不裁成1627
```

先前 `check_data_evidence.py` 专为7b所引用8a37工具树锁版，会拒绝公共工具已变化的树；旧证据仍到旧提交复跑。本增量以以上定点测试和新JSON回执核现行查询，没有绕开原锁版检查或把旧失败改成过去已经通过。完整角色可知/World长轨测试本批未重跑，既有收件人规则未修改。
