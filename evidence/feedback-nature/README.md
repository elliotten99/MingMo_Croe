# Natural and population feedback audit

Base: `8a37a6ecfb45ff9bc116f6c26071f6288914d7c4`, independent `agent/feedback-nature` worktree. No runtime rule was changed: the inspected cases did not reproduce a natural-domain defect or duplicate labor allocation. No additional NAT outcome switch is needed; existing physical food, care and housing rules continue independently of the new decision-feedback option.

## Actual care → later harvest → settled tax

`NatureFeedbackChecks.Run()` uses the seven actual domain handlers and the existing seed-0 1640 opening. Its sole counterfactual sets the already positive `middle_yangtze.care_slots` to zero and re-seals opening provenance. It adds no people, food, money, medicine, rate or region. The portable C#8 test is `tests/MingMo.Tests/NatureFeedbackChecks.cs`; shared `Program.cs` is intentionally untouched. Integration can register `Check("nature-feedback", NatureFeedbackChecks.Run);`.

`care-counterfactual.json` records the actual 18-month results for Core source `6d4ee42586711f6756a63d22afdcf11fa37c1067a6e1c9d942d160e23ac95762`. At M1 care uses 3 worker-months versus 0 and waiting is 0 versus 3. Seasonal production remains 0 in both. By M4 actual harvest is 400 versus 388, with identical water 30/30; later positive harvest differences occur at M7, M11 and M16. All reported workers share the same actual adult pool.

Actual settled tax is 37 versus 36 over 18 months. The differing pool is M18 silver 3 versus 2, basis `regional-return/middle_yangtze/15`, starts M17 and arrives M18 in `treasury:ming`. This is the controlled care-capacity change's total downstream effect, not a direct conversion of a particular harvest into tax or a wage-tax claim. Pool IDs, dates, state hashes and monthly facts are retained in the JSON.

The separate pure response boundary preserves chronic malnutrition: after six insufficient-food periods, one full-food period does not erase debt. A further eligible food/care period recovers existing frailty (147 bp, or 205 with eligible supplied medicine); continued hunger gives 0 recovery. These are synthetic response units, not clinical estimates or a substitute for delivery evidence.

Re-run against a built actual Core DLL (the runner restores only local SDK references, with no NuGet sources):

```sh
../dotnet-sdk/dotnet build -c Release tests/MingMo.Tests --nologo
python -B evidence/feedback-nature/run_care_counterfactual.py
```

For a later build, pass `--core /absolute/path/MingMo.Core.dll --out /path/to/new-result.json`; do not overwrite or relabel the recorded baseline as a later rule version.

## Whole-world allocation and pharmacy custody

`audit_baseline.py` reads QA's immutable ordinary/pressure/buffer 72-month worlds. It checks the compressed file hashes against the QA manifest, exact source and cutoff, and all 4,104 region-months. Agriculture + allocated nonfarm + land work + bast establishment + housing loss equals the same social productive pool; all care, teaching, service and household roles stay within actual working-age residents. Medicine care workers are already part of care workers and are not counted twice.

Medicine consumption never uses a current-period new delivery. Opening care stock plus actual incoming medicine minus actual use matches every closing stock and the World consumption meter. All three cases use 517 medicine units; housing work loss is respectively 0/11/11 worker-months. The audit records one eligible delivered-medicine recovery chain and one useful ineffective case: central-plains M13 actually completes 3 care units, but M14 still lacks 57 food units and has zero frailty recovery. Care completion alone does not guarantee recovery.

```sh
python -B evidence/feedback-nature/audit_baseline.py --input-dir ../qa-independent/feedback-baseline-8a37a6e --out evidence/feedback-nature/baseline-audit.json
```

The input files are external raw QA evidence, not copied into this commit. `baseline-audit.json` retains manifest/hash/command, original fact references, source funds and state hashes so the audit can be repeated where those files are available. Linked observations are not a complete single-cause counterfactual.

## Separately versioned final shelter review

`audit_shelter_final.py` only reads final-source `226453a96e35e65e5aa83446dfc86261392d0a90b018f5057266318972c08186`. It must not be merged numerically with the Core6d baseline above. The positive and service-off worlds stop M72; the strict one-local-receipt-cut world stops M63. Its only receipt intervention is `stat/51/region%3Alingnan/region%3Alingnan/local_recovery_return/` at day 1530.

M53 Lingnan actual service-hosted residents are 1 versus 0, unsheltered 1 versus 2. M54 NAT reads `housing/lingnan/53`: 1 versus 2 remaining unhoused residents, both at 2500 bp work loss. Both round to 0 lost worker-months and 152 workers before/after. The receipt-cut comparison has identical selected natural physical results M54–63. This proves the input connection and a valid integer-threshold no-effect case; a bed/person is not automatically a released worker.

The longer service-off comparison includes opportunity costs: the positive world allocates one additional public worker-month at M57/M62/M64; M64 farm labor is 149 versus 150 and grain 221 versus 222, with water 22/22 and housing work loss 0/0. M57 and M64 shifts link to M58/M65 actual reception completions; M62 has no M63 completion, so an allocation must not be called completed service. No natural rule was changed to force a benefit. These figures do not identify a water-capacity or new-illness effect.

```sh
python -B evidence/feedback-nature/audit_shelter_final.py --qa-root ../qa-independent --out evidence/feedback-nature/final-shelter-audit.json
```

The natural domain consumes actual prior closed-account shelter facts. It never treats a public completion, unused invitation or administrative permission as people already housed. The one-batch knowledge lag remains intentional. Scope is aggregate synthetic physical response and finite custody, not a clinical, individual-family or complete migration model.
