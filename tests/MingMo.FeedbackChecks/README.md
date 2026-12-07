# Independent feedback QA

This optional headless project calls the formal `Game.Open`, `AdvanceTo`, `Save` and `Restore` only. It contains custody identities and evidence checks, not a world rule or allocator. It is kept outside the normal fast test runner.

The seven inventory identities count every actual holder and outstanding physical pool at each cutoff. Housing subsets use the post-natural, pre-flow census. Candidate references must already have reached the same policy actor before its decision, and candidates share the recorded remaining budget. A passed ledger does not sign a complete feedback loop.

```sh
dotnet build tests/MingMo.FeedbackChecks/MingMo.FeedbackChecks.csproj -c Release --configfile NuGet.Config
dotnet tests/MingMo.FeedbackChecks/bin/Release/net8.0/MingMo.FeedbackChecks.dll --case pressure --months 72 --out NEW_DIRECTORY
```

`tools/run_feedback_checks.py` compiles only this independent entry point against a frozen real Core DLL, verifies its reported source identity, and can ask the corresponding formal CLI to resume the same day-359 save through day 390. The baseline scenarios always enable the existing cabinet, classified assets and paid repair candidates. `ordinary` disables history; `pressure` and `buffer` share the same historical inputs and differ only in opening water profile. Optional `--set DOMAIN KEY INTEGER` applies an explicitly recorded public parameter; it never changes a holder or a rule.

`tools/analyze_feedback_paths.py` preserves late candidate facts, missing rank records, actual aid pools, same-recipient production/tax context and housing paths. Temporal joins do not prove causality. `tools/diagnose_interest_gaps.py` separately inspects recent physical supply, actual tax/work and local/upper receipt prerequisites; private trade is not promoted to a public regional report. `tools/compare_feedback_receipts.py` validates exact settled payment provenance and compares actual handovers under the single receipt-order switch, accepting a zero effect.

To isolate one real pending local receipt, use `--hold ID --hold-month SOURCE_MONTH`; the tool records the intervention and tests that existing physical balances remain unchanged. Inspect the same recipient, purpose, original pool, decision window and actual subsequent settlement. Never substitute a hash difference, quote, construction start or service certificate for a physical result.

`tools/verify_local_shelter_path.py` compares the same actually funded/worked local certificate with one withheld reply and with the broader office-feedback switch. It deliberately preserves the strict red gate if the office switch also removes the original funding. `matched-single-receipt-checks.json` separately reports the matched money/work experiment. The combined command can therefore exit 1 even when the one-receipt test passes; this is an unmet counterfactual-matching requirement, not an invented world regression. Actual labor, crop and tax differences remain separate from place occupancy and public-work opportunity cost.
