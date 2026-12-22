# V6 进展与复跑

[协作区](README.md) · [实时任务表](BOARD.md) · [设计](DESIGN.md)

## 2026-12-22　启动与基线

**V6-001。** 公开基线 `6758549b0e1236ec61a43dbe3ddbfce1cedcfe04`，核心 SHA-256 `64ff34f6c0207e03cca87194b777cef34f0dbe6acbe298c7d1c00b5668175111`。核对 [#9](https://github.com/elliotten99/MingMo_Croe/issues/9) 及开放 [#19](https://github.com/elliotten99/MingMo_Croe/pull/19)、[#23](https://github.com/elliotten99/MingMo_Croe/pull/23)。后两项仍分别跟踪产物归属、工资时点。V6 在独立工作树推进，不接管旧分支。普通 V5 显式传 `--world-baseline daily-world-v5`，联动用 `--whole`。

**V6-002。** 设计与责任表接续 V5。看板按依赖排序领取，按任务分别复核。重建与检查命令见[协作区](README.md)。

**V6-003。** 复用上述公开核心的联动自然组，1627 起、种子 0 和 1，各 19 区 × 731 日。采集器 SHA-256 `170fe43ddcbb3a5233be757dd3e141e44eb8bc240e7dac0fd51f4fb81e7a1c2e`。这是同一合成开局的两个种子。下表的零工班指地区有人且家庭可用工班字段为零。一次回升只表示该字段转正。

| 种子 | 有居民地区日 | 零工班地区日 | 零工班段 | 回升 | 回升后再断 | 末日仍为零 | 窗末回升待观察 |
|---|---:|---:|---:|---:|---:|---:|---:|
| 0 | 13,889 | 6,889 | 19 | 7 | 6 | 12 | 1 |
| 1 | 13,889 | 6,875 | 19 | 7 | 6 | 12 | 1 |

未观察到再次中断的两段均为截尾，不能判持续恢复。下一步据最后可用日核食物总量、照护与适任、实际农工、在途、接驳及下一季再投入。相邻时点不证明因果。跨核心的未发布候选单独验证，不混入上表。

**V6-006。** 月末登记的可用人力在当日没有案卷班时绕过出勤与修渠扣除。先核出勤、当日渠班和资格变化，再比较公共事务、市场、税册与迁入核验。可征额、报告送达、上级授权、实际解付分别取证。

## 复核与交接

在对应核心与采集器上运行，结果目录置于工作树外。已有对应原账先传 `--cached-only` 配合 `--cache-dir`，没有匹配时另采。每份原账和同名清单必须成对保留。

```sh
python -B tools/core_identity.py
python -B tools/v5_panel.py --whole --cases normal --seeds 0 1 --days 731 --out ../v6-panel
python -B tools/v6_work_windows.py "$RUN"
python -B tools/v5_shortages.py "$RUN"
```

`RUN` 为一份对应的 `normal-*-731-*.jsonl.gz`。为每个种子分别运行后两条命令。仅靠工作量统计不判恢复。私有交接留运行配置、完整日志、回执、首次分歧与仍未解释的负例。全域第一关、长期恢复、史料校准、Unity 和跨平台交付分别开放。
