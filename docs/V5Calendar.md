# 明末时间换算 · mingmo.calendar/1

`MingMo.Core.Continuity.HistoricalCalendar` 只把开局资料与世界已过整秒换成读数。
查询不推进时间，不改存档、旧经营月、农事、期限或结批顺序。两次读取相同世界秒应得到相同内容。

## 零点与精度

- 开局只有年月。以 `Opening.StartYear/StartMonth` 公历首日 00 时为**模拟约定**，例如 1627-01-01 和 1644-12-01。史料只有月份时，史实本身仍保留月份精度。公历供研究对照，不能推出当地当年的用历习惯。
- 每日 86,400 秒，连续日从 1 起，午夜换日。子时从 23 时起跨午夜，其余时辰各两个模拟小时。没有夏令时、地方真太阳时或更点校正。公历日期为无时区的 `DateTime`。
- 1627-01-01 至 1644-12-31 的农历日和节气候选按**日**换界。窗口左闭右开。暂取初一至初十、十一至二十、廿一至月底为上中下旬，小月末旬 9 日，大月末旬 10 日。闰月独立分旬。旬尾日期不产生提交事件。
- 1627-01-01 对应重建农历 1626 年十一月十四，处于冬至至小寒窗口。1627-02-16 是正月初一。1640-02-22 是闰正月初一。旧制每 30 日结算一次，不能据此推算历月。
- 区间外的农历及节气读数为空。仅为计算窗口端点保留前后的界桩。公历超出 `DateTime` 范围时仍有连续日、日内秒、时辰。

## 接口

`Read(opening, seconds)` 返回只读 `CalendarReading`。逆向调用 `ToElapsedSeconds(opening, date)` 或
`FromLunar(opening, year, month, isLeapMonth, day, secondOfDay)`。开局以前、非整秒、带时区、无效闰月和越界农历日期均拒绝。

`ReadRecord(opening, seconds)` 每次返回独立副本。表外字段缺失，调用方应先判定 `calendar_basis`，避免把缺值读作 0。

| 字段 | 含义 |
| --- | --- |
| calendar_version, epoch_basis, calendar_basis | 映射版本、模拟零点与重建范围状态 |
| elapsed_seconds, continuous_day, second_of_day, double_hour | 已过整秒、连续日、日内秒与时辰地支 |
| gregorian_date, gregorian_year, gregorian_month, gregorian_day | 公历 ISO 日期与年月日 |
| lunar_year, lunar_month, leap_month, lunar_day, lunar_month_length | 农历年份采用该正月所在公历年，闰月标志 1 表示闰，0 表示常月 |
| xun, xun_days, xun_end_seconds, lunar_month_end_seconds | 旬序 1–3、旬长、旬和月结束处的世界秒，均为排他上界 |
| solar_term, solar_term_start, solar_term_end_exclusive, solar_term_precision | 平气名称、起止公历日与精度 |
| agriculture_window, regional_basis | 仅作候选。地方农时、当地采用的历书、衙署期限均未核准 |

## 证据与冲突

生成只用 [6tail/lunar-csharp 1.7.0](https://github.com/6tail/lunar-csharp/tree/6408ebd4a4de7c70b45ab68ef4e2eaa1f33f8eb0) 的 [MIT 许可](https://github.com/6tail/lunar-csharp/blob/6408ebd4a4de7c70b45ab68ef4e2eaa1f33f8eb0/LICENSE) 版本。
用 `Lunar.Day == 1` 标月首，负月份标闰。用 `Lunar.JieQi` 找名称和邻近日期，再由 `ShouXingUtil.CalcQi` 取此期的平气历日。
例如 1627 年小寒，天文定气落在 1 月 5 日，平气落在 1 月 6 日。采用后者，不能把窗口开始秒当成交节实测时刻。

独立比对由 [ytliu0/ChineseCalendar](https://github.com/ytliu0/ChineseCalendar/tree/2900a9782910b15532440c293e748c7ba10e21cb) 的外部程序执行。
其 [GPL-3.0](https://github.com/ytliu0/ChineseCalendar/blob/2900a9782910b15532440c293e748c7ba10e21cb/LICENSE) 代码、原表和输出均不随工程分发。
调用默认历区的 `ChineseToGregorian`、`sortMonths` 和 `addCalSolterms`，按朔日、年份、月序、闰标和节气序日比较。
实测区间内 223 个朔日（6 个闰月）、432 个节气，同加前后界桩为 225 和 434 个，固定版本间未见差异。
两套工具可能共用底层史料，结果一致只能支持算法复核。

[《明朝的定朔计算及历表朔日订正》](https://github.com/ytliu0/ChineseCalendar/blob/2900a9782910b15532440c293e748c7ba10e21cb/src/MingCalendar_simp.html)
援引[崇祯二年](http://catalog.digitalarchives.tw/item/00/07/ec/d6.html)及[崇祯十二年](http://catalog.digitalarchives.tw/item/00/07/ec/da.html)历书。
该研究指出 1639 年五月朔接近午夜，不同推步法可差一日。此表两路均得公历 6 月 1 日，作为回归样点。
这里只核阅了研究说明，未逐页校勘历书原件，未确认任何地区的颁行或执行情况。

## 复算

运行时仅需纯 C# 表。日常检查离线运行。

```sh
dotnet run -c Release --project tests/MingMo.CalendarChecks
```

可选复算需 Python 3.12 和 .NET 8 SDK。独立比对另需 Node.js（实测 v24）。将固定版本 zip 保存在仓库外，工具校验所用文件及许可的内容摘要，在分开的临时目录运行，不安装 NuGet 或 npm 包。

```sh
curl -fLsS https://codeload.github.com/6tail/lunar-csharp/zip/6408ebd4a4de7c70b45ab68ef4e2eaa1f33f8eb0 -o /tmp/lunar.zip
curl -fLsS https://codeload.github.com/ytliu0/ChineseCalendar/zip/2900a9782910b15532440c293e748c7ba10e21cb -o /tmp/cross.zip
python -B tools/v5_calendar.py /tmp/lunar.zip --compare /tmp/cross.zip
```

省略 `--compare` 也能单独复算 MIT 来源。默认只核对，显式加 `--write` 才替换生成表，遇冲突先停止。表内日期编码 YYYYMMDD，月份标签为 YYYYMM，闰月整体取负。
本版生成表 SHA-256 为 `82ebee7f8b92234fc0c59344a885e00278d01ae71f71780dd17fbfc198c0d6ae`。升级表、历制或零点前需同步评估映射版本与旧档解释。

## 6tail 许可原文

```
MIT License

Copyright (c) 2022 6tail

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
