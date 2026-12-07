# 岭南安置许可对照

源码核验于 `98a3a169e45f38a7da7a7c2f99cf1b1575efdc8a`，工具锁定规则 `226453a96e35e65e5aa83446dfc86261392d0a90b018f5057266318972c08186`。从仓库根目录用 .NET 8 执行。最后一个参数是结果目录，可换成 Windows E 盘上的私有目录或云端私有目录。首次取证请使用新目录。

```sh
dotnet run --project tests/MingMo.ShelterPermitCheck -c Release -- verify ./shelter-permit-results
dotnet run --project tests/MingMo.ShelterPermitCheck -c Release --no-build -- replay ./shelter-permit-results
```

两局均由正式 `Game.Open` 从 1640 年、种子 0 推进 60 个月。开局使用江淮浅储、史压、建筑资产、付价采购和入住反馈，沿用原财政议程（`cabinet_opportunity.enabled=0`）。在对照局，第 51 月公署已经完成办工、出具地方证；该证尚待递送时，仅在当地收件地址执行一次 `WithholdStatistic`。发往明廷的同月回报照常送达。

`verify` 输出 `delivered.save`、`withheld.save` 和 `permit-evidence.json`。证据含各笔实际恢复款的来源、出库和实收月份，两次工单的出工、银耗、持证经办、原凭证和复核来文，以及第 51–60 月实际入住、释放与公署可见回报。第 53 月正例安置 1 人、剩 1 人失住，扣证局 2 人均未安置。第 55 月公署才读到正例的入住；第 58 月另一张新证在两局均可用于第 60 月的安置。`replay` 从两个存档各自重建整个世界，复核存档、状态摘要和同案断言，再逐字段核对证据。通过时返回 0。
