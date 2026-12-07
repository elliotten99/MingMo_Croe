using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // A frozen source catalogue, not a writer of ownership, debts or history.
    // The listed numbers in the playable opening remain synthetic scenario data.
    public static class OpeningEvidence
    {
        public const string Version = "opening-evidence/1";
        static readonly string[] Domains = { "opening", "tenure", "credit", "cotton", "justice", "history" };
        static readonly HashSet<string> Jiangnan = new HashSet<string>(new[] { "suzhou", "songjiang", "nanjing" }, StringComparer.Ordinal);
        const string Xiuning = "徽州府休宁县材料样区";

        static Record Copy(Record source)
        {
            var r = new Record();
            foreach (var p in source.Text) r.Text.Add(p.Key, p.Value);
            foreach (var p in source.Numbers) r.Numbers.Add(p.Key, p.Value);
            r.Refs.AddRange(source.Refs); return r;
        }

        static Record Source(string id, string title, string url, string kind, string place,
            string time, string supports, string limits, int first = 0, int last = 0)
        {
            var r = new Record();
            r.Text["id"] = id; r.Text["kind"] = "source"; r.Text["title"] = title;
            r.Text["url"] = url; r.Text["material_kind"] = kind; r.Text["material_place"] = place;
            r.Text["material_time"] = time; r.Text["supports"] = supports; r.Text["limits"] = limits;
            r.Text["numeric_historical_status"] = "unknown";
            r.Text["source_time_status"] = first == 0 ? "unknown" : "dated";
            r.Text["classification"] = kind == "synthetic_procedure" ? "synthetic" : "source_structure";
            if (first > 0) { r.Numbers["source_year_first"] = first; r.Numbers["source_year_last"] = last; }
            return r;
        }

        public static SortedDictionary<string, Record> DefaultSources()
        {
            var s = new SortedDictionary<string, Record>(StringComparer.Ordinal);
            Action<Record> add = r => s.Add("source/" + r.S("id"), r);
            var tenancy = Source("xiuning_tenancy_transcription", "张可辉，明清地权契约研究所引休宁转佃契",
                "https://html.rhhz.net/njnydxxbskb/20170515.htm", "secondary_transcription",
                "徽州府休宁县；nanjing聚合区中的局部材料，不是整个区域",
                "转录涉及1641年回佃与1642年转佃；原契日期采用原历",
                "同田可有不同经营与收益层次，正租、小租和转佃依据须分列。",
                "未独立核见原契；不推算全国地权、地价、租率或每户实际欠租。", 1641, 1642);
            tenancy.Text["primary_document_status"] = "not_independently_examined";
            tenancy.Text["locator"] = "张可辉，2017，南京农业大学学报（社会科学版）17(5):138–149，一（一）；所引明清徽州社会经济资料丛编第一辑424页";
            tenancy.Text["verification"] = "secondary_text_rechecked"; add(tenancy);
            var credit = Source("chen_jiru_seasonal_credit", "元明书翰第七十四册，陈继儒尺牍，故书00035600001",
                "https://digitalarchive.npm.gov.tw/opendata/Pub/Detail/19929?dep=P&mode=full", "museum_object_transcription",
                "江南语境的租户与田主；本条未确认所论县名",
                "明代书信；本条未确认确切写作年",
                "按季节归还工本的旧例与灾时借粮、平粜建议不同；出借仍需田主意愿及余力。",
                "建议不是已放债；不得据此校准全国利率、借款额、履行率或所有江南县份。没有县年样本。 ");
            credit.Text["verification"] = "museum_transcription_rechecked";
            credit.Text["locator"] = "馆藏作品号故书00035600001，馆方释文；县名和确年未定";
            credit.Text["attribution"] = "国立故宫博物院，台北，CC BY 4.0"; add(credit);
            var cotton = Source("naifu_cotton_process", "宋应星，天工开物·乃服，布衣、赶、弹、纺",
                "https://www.shidianguji.com/book/7246308978584453155/chapter/1JAUW6SYNXD8B_45", "technical_text",
                "棉作连续工序；原文明指松江织造与芜湖浆染，二者不能互换",
                "1637年刊本的技术记述；不是逐县逐年产销统计",
                "去籽、弹花、纺纱、织造有前后投入，松江有明确的织造地域参照。",
                "不标定棉额、工日、产量、工价，也不能禁止其他地区采用合成棉织机制。", 1637, 1637);
            cotton.Text["time_semantics"] = "publication_reference";
            cotton.Text["locator"] = "乃服，布衣、赶、弹、纺；松江织造与芜湖浆染分别记述";
            cotton.Text["verification"] = "online_transcription_rechecked"; add(cotton);
            var law = Source("ming_law_normative", "大明律集解附例卷二十二·诉讼",
                "https://zh.wikisource.org/wiki/大明律/22", "normative_compilation",
                "明代规范；地方管辖、实际执行及他政体承继另证",
                "条文及附例跨期；本条未核每县的施行版本和日期",
                "受理、管辖、回避与裁断须区别，规范不等于实际办理。",
                "不提供地方胜率、办理容量、执行期限或新政体是否沿用的事实。");
            law.Text["verification"] = "online_normative_text_rechecked";
            law.Text["locator"] = "卷二十二诉讼，越诉、告状不受理、听讼回避；附例版本及地方执行另证";
            add(law);
            add(Source("synthetic_local_civil_procedure", "本批合成地方民事承办规则", "", "synthetic_procedure",
                "本档各有权承办者", "按真实本档权限与期间", "供可执行样件分开受理、裁断和实际执行。",
                "不是历史法条或地方施行实况；不能以此给予司法权限。"));
            add(Source("jianghuai_drought", "Chen等，崇祯旱情时空研究",
                "https://cp.copernicus.org/articles/20/2287/2024/", "historical_reconstruction", "江淮，非全国同幅冲击",
                "1640–1641年区域报旱", "限定外部暴露的地区与时窗；旱情与饥荒须经过本档资源和应对传导。",
                "不标定2500bp、水库、农时、人口或固定饥荒结局。", 1640, 1641));
            add(Source("beijing_transition", "故宫博物院，清廷迁都北京",
                "https://www.dpm.org.cn/court/event/159873.html", "museum_chronology", "北京及清廷相关纪事",
                "1644年；原材料日期与模型检查窗分开", "支持局部历史对照及晚期开局的有限背景。",
                "不证明全图同日换隶、法理继受或各地立即知情。", 1644, 1644));
            add(Source("southern_court", "故宫博物院，南明弘光政权及其覆灭",
                "https://www.dpm.org.cn/court/event/159031.html", "museum_chronology", "南京相关机构及政局",
                "1644年起的局部纪事", "支持晚期南京机构背景和比较问题。",
                "不能把整个南方的控制、财政、承认涂成相同状态。", 1644, 1644));
            add(Source("northwest", "故宫博物院，兴朝通宝考",
                "https://www.dpm.org.cn/research_talk/252316.html", "museum_study", "西北结社及大顺相关背景；不是逐区控制表",
                "晚明相关纪事；本条未把各处控制日期逐一校定", "提供西北相关主体与历史对照的来源线索。",
                "不能证明本包逐区逐年的民事控制、预算或所有地权；本轮未重读原PDF。"));
            add(Source("crop_water", "沈氏农书，江南水田农事与排灌",
                "https://upload.wikimedia.org/wikipedia/commons/7/7f/NLC511-023031404036407-36514_%E8%BE%B2%E8%AA%AA.pdf#page=26", "local_agricultural_text",
                "江南水田经验；渭水等应用为机制外推", "未用本条确定每个晚明开局年的实测水量",
                "水分、作季与实际排灌劳动共同制约农事。", "水量、蒸发、容量与减产系数均为合成。"));
            add(Source("grain_carriage", "毕自严度支奏议，仪真兑运个案",
                "https://www.shidianguji.com/book/CADAL02082992/chapter/1lanufgv65fl5", "official_transport_case",
                "仪真官运与回程；jianghuai聚合区内的局部线路", "崇祯二年原历四月初六",
                "交割、冻阻、修船和回程责任可限制实际通达。", "不标定全国商路容量、民运期限或地方交易习惯。", 1629, 1629));
            return s;
        }

        static Record Binding(RegionSpec r, string domain, string classification, string scope, params string[] sources)
        {
            var b = new Record(); b.Text["id"] = "binding/" + r.Id + "/" + domain;
            b.Text["kind"] = "binding"; b.Text["region"] = r.Id; b.Text["domain"] = domain;
            b.Text["classification"] = classification; b.Text["scope"] = scope;
            b.Text["numeric_classification"] = "synthetic"; b.Text["numeric_historical_status"] = "unknown";
            b.Text["legal_polity"] = r.LegalPolity; b.Text["opening_controller"] = r.Controller;
            b.Text["custom_historical_status"] = "unknown";
            b.Numbers["model_year_first"] = 1627; b.Numbers["model_year_last"] = 1644;
            b.Refs.AddRange(sources); return b;
        }

        static void Boolean(RegionSpec r, string name)
        {
            if (r.Numbers.TryGetValue(name, out var value) && value != 0 && value != 1)
                throw new ArgumentException("Invalid evidence scenario switch: " + name);
        }

        public static void Apply(Opening opening)
        {
            if (opening == null || opening.StartYear < 1627 || opening.StartYear > 1644)
                throw new ArgumentOutOfRangeException(nameof(opening));
            var catalog = DefaultSources();
            foreach (var pair in opening.Regions)
            {
                var r = pair.Value;
                if (r.Id != pair.Key) throw new ArgumentException("Evidence needs the canonical region identity.");
                Boolean(r, "seasonal_working_credit_allowed"); Boolean(r, "seasonal_working_credit_extrapolation");
                bool regional = Jiangnan.Contains(r.Id), extrapolate = r.N("seasonal_working_credit_extrapolation") == 1;
                if (!r.Numbers.ContainsKey("seasonal_working_credit_allowed"))
                    r.Numbers["seasonal_working_credit_allowed"] = regional || extrapolate ? 1 : 0;
                if (r.N("seasonal_working_credit_allowed") == 1 && !regional && !extrapolate)
                    throw new ArgumentException("Seasonal credit outside the reference region needs explicit extrapolation.");
                r.Text["seasonal_working_credit_basis"] = regional ? "chen_jiru_seasonal_credit" : extrapolate ? "explicit_synthetic_extrapolation" : "unknown";
                // An unbound region still has a synthetic cotton process. The
                // unknown source is not zero output and is never an industry ban.
                r.Text["cotton_process_basis"] = r.Id == "songjiang" ? "naifu_cotton_process" : "unknown";
                var numeric = Binding(r, "opening", "synthetic", "本开局合成账户、季节、运能、社会容量与政策权重；不是逐年历史统计。", "crop_water");
                numeric.Text["synthetic_fields"] = "People,Grain,Silver,YieldPerMonth,NeedPerMonth,WaterNeed,SoilCapacity,OpeningSoilWater,SoilEvaporationBp,GrowingMonths,HarvestMonths,YieldByMonthBp,RouteCapacity,TravelDays,CareSlots,TrainingSlots,TaxCapacity,PolicyWeights";
                numeric.Text["historical_population_status"] = "unknown"; numeric.Text["historical_tax_rate_status"] = "unknown";
                numeric.Text["historical_land_area_status"] = "unknown"; numeric.Text["historical_price_status"] = "unknown";
                numeric.Text["authority_classification"] = "scenario_legal_and_actual_columns_separate; historical_examples_do_not_calibrate_all_districts";
                if (r.Id == "jianghuai") numeric.Refs.Add("grain_carriage");
                catalog.Add(numeric.S("id"), numeric);
                var tenure = Binding(r, "tenure", r.Id == "nanjing" ? "local_subregion_reference" : "synthetic",
                    r.Id == "nanjing" ? Xiuning + "；仅该材料子区，多层租不得扩为整个nanjing。" : "普通自营/租作是合成；未用休宁契例证明本区习惯。",
                    r.Id == "nanjing" ? new[] { "xiuning_tenancy_transcription" } : new string[0]);
                tenure.Text["required_locality_for_layered_reference"] = r.Id == "nanjing" ? Xiuning : "not_locally_attested";
                tenure.Text["rights_columns"] = "legal_title;operating_right;actual_cultivator;rent_obligations";
                tenure.Text["migration_transfers_land"] = "false";
                if (r.S("land_source_ref") == "xiuning_tenancy_transcription" &&
                    (r.Id != "nanjing" || r.S("land_locality") != Xiuning))
                    throw new ArgumentException("The Xiuning transcription cannot represent another locality or the entire aggregate.");
                catalog.Add(tenure.S("id"), tenure);
                var credit = Binding(r, "credit", regional ? "regional_context_extrapolation" : extrapolate ? "explicit_extrapolation" : "unknown_local_institution",
                    regional ? "江南参照；尺牍确县、确年未定，不声称本区每县皆有。" : "未核本地区季借旧例；普通合成贷款仍可执行。",
                    regional || extrapolate ? new[] { "chen_jiru_seasonal_credit" } : new string[0]);
                credit.Numbers["scenario_seasonal_option"] = r.N("seasonal_working_credit_allowed");
                credit.Numbers["scenario_explicit_extrapolation"] = extrapolate ? 1 : 0;
                credit.Text["zero_means"] = "scenario_option_not_enabled;not_historical_absence";
                credit.Text["ordinary_credit"] = "synthetic_still_available"; credit.Text["historical_interest_rate_status"] = "unknown";
                credit.Text["term_numbers"] = "two/four model periods are synthetic; never historical annual interest";
                catalog.Add(credit.S("id"), credit);
                var cotton = Binding(r, "cotton", r.Id == "songjiang" ? "local_technical_reference" : "synthetic",
                    r.Id == "songjiang" ? "乃服明确松江织造；芜湖浆染不可改称松江或全国织造样本。" : "合成棉织可运行；本条无此地的确定出处。",
                    r.Id == "songjiang" ? new[] { "naifu_cotton_process" } : new string[0]);
                cotton.Text["cotton_process_basis"] = r.Text["cotton_process_basis"];
                cotton.Text["historical_cotton_output_status"] = "unknown";
                catalog.Add(cotton.S("id"), cotton);
                var justice = Binding(r, "justice", "normative_reference_execution_unverified",
                    "法理、实占、受理、裁断和执行分列；他政体沿用明律未证。", "ming_law_normative", "synthetic_local_civil_procedure");
                justice.Text["opening_normative_basis"] = r.LegalPolity == "ming" && r.Controller == "ming" ? "ming_law_normative" : "synthetic_local_civil_procedure";
                justice.Text["local_execution_status"] = "unverified"; catalog.Add(justice.S("id"), justice);
                var history = Binding(r, "history", "comparison_and_scoped_pressure", "史料不宣布本档结局；外部暴露、实际条件与比较分开。");
                if (r.Id == "jianghuai") history.Refs.Add("jianghuai_drought");
                if (r.Id == "shuntian") history.Refs.Add("beijing_transition");
                if (r.Id == "nanjing") history.Refs.Add("southern_court");
                if (r.Id == "xian" || r.Id == "shaanxi_frontier") history.Refs.Add("northwest");
                if (history.Refs.Count == 0) history.Text["classification"] = "no_local_historical_template";
                history.Text["control_changed_by_date"] = "false"; catalog.Add(history.S("id"), history);
            }
            opening.Evidence = catalog;
            opening.Metadata.Text["opening_evidence_version"] = Version;
            opening.Metadata.Text["opening_evidence_digest"] = WorldSave.Digest(catalog);
            opening.Metadata.Text["opening_evidence_archive_policy"] = "same_version_exact_resume;no_backfill_of_catalog_rights_or_balances_into_old_saves";
        }

        static void Validate(Opening opening, string region, int year)
        {
            if (opening == null || !opening.Regions.ContainsKey(region)) throw new ArgumentException("Unknown evidence region.");
            if (year < 1627 || year > 1644) throw new ArgumentOutOfRangeException(nameof(year), "Evidence query supports 1627–1644 only.");
            if (opening.Metadata.S("opening_evidence_version") != Version || opening.Evidence.Count == 0 ||
                opening.Metadata.S("opening_evidence_digest") != WorldSave.Digest(opening.Evidence))
                throw new InvalidOperationException("Opening evidence missing or changed; no implicit historical backfill.");
            foreach (var domain in Domains)
                if (!opening.Evidence.ContainsKey("binding/" + region + "/" + domain)) throw new InvalidOperationException("Incomplete region evidence.");
            var r = opening.Regions[region]; var credit = opening.Evidence["binding/" + region + "/credit"];
            if (!r.Numbers.TryGetValue("seasonal_working_credit_allowed", out var allowed) || allowed != credit.N("scenario_seasonal_option") ||
                r.N("seasonal_working_credit_extrapolation") != credit.N("scenario_explicit_extrapolation") ||
                r.S("cotton_process_basis") != opening.Evidence["binding/" + region + "/cotton"].S("cotton_process_basis"))
                throw new InvalidOperationException("Scenario choices changed after evidence freezing; rebuild the opening explicitly.");
        }

        public static List<Record> Query(Opening opening, string region, int year, string domain = "")
        {
            // Developer/research view of the frozen catalogue, never an actor's
            // inbox. A future publication is not made known to world subjects.
            Validate(opening, region, year);
            if (domain != "" && !Domains.Contains(domain, StringComparer.Ordinal)) throw new ArgumentException("Unknown evidence domain.");
            var result = new SortedDictionary<string, Record>(StringComparer.Ordinal);
            foreach (var name in Domains.Where(d => domain == "" || domain == d))
            {
                var binding = Copy(opening.Evidence["binding/" + region + "/" + name]);
                binding.Numbers["query_year"] = year; binding.Numbers["selected_opening_year"] = opening.StartYear;
                binding.Numbers["selected_opening_month"] = opening.StartMonth;
                binding.Text["query_is_running_world_state"] = "false";
                binding.Text["query_audience"] = "developer_research_not_actor_knowledge";
                binding.Text["selected_opening_legal_polity"] = binding.S("legal_polity");
                binding.Text["selected_opening_controller"] = binding.S("opening_controller");
                binding.Text["authority_values_apply_to"] = "selected_opening_only;not_a_new_opening_at_query_year_or_live_control";
                binding.Text.Remove("legal_polity"); binding.Text.Remove("opening_controller");
                result.Add(binding.S("id"), binding);
                foreach (var id in binding.Refs)
                {
                    if (!opening.Evidence.TryGetValue("source/" + id, out var original)) throw new InvalidOperationException("Unknown evidence source reference.");
                    var source = Copy(original);
                    source.Numbers["query_year"] = year;
                    if (!source.Numbers.ContainsKey("source_year_first")) source.Text["query_time_relation"] = "source_date_unknown;mechanism_application_not_dated_history";
                    else if (source.S("time_semantics") == "publication_reference") source.Text["query_time_relation"] = year >= source.N("source_year_first") ? "technical_publication_reference" : "prepublication_mechanism_extrapolation";
                    else source.Text["query_time_relation"] = year >= source.N("source_year_first") && year <= source.N("source_year_last") ? "within_documented_sample_years" : "temporal_extrapolation";
                    result["source/" + id] = source;
                }
            }
            return result.Values.ToList();
        }

        public static bool SeasonalWorkingCreditAllowed(Opening opening, string region, int year)
        {
            Validate(opening, region, year);
            if (!opening.Regions[region].Numbers.TryGetValue("seasonal_working_credit_allowed", out var enabled))
                throw new InvalidOperationException("Unconfigured seasonal credit choice is not zero.");
            return enabled == 1;
        }

        public static string JusticeBasis(Opening opening, string region, string controller, string legalPolity)
        {
            Validate(opening, region, opening.StartYear);
            return controller == "ming" && legalPolity == "ming" ? "ming_law_normative" : "synthetic_local_civil_procedure";
        }
    }
}
