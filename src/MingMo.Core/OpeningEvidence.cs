using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // A frozen source catalogue, not a writer of ownership, debts or history.
    // The listed numbers in the playable opening remain synthetic scenario data.
    public static class OpeningEvidence
    {
        public const string Version = "opening-evidence/3";
        static readonly string[] Domains = { "opening", "tenure", "credit", "cotton", "justice", "history" };
        static readonly string[] RegionalDomains = { "fiber", "fiscal", "office" };
        static readonly HashSet<string> Jiangnan = new HashSet<string>(new[] { "suzhou", "songjiang", "nanjing" }, StringComparer.Ordinal);
        const string Xiuning = "徽州府休宁县材料样区";
        const string Fujian = "福建材料样区";
        static readonly string[] BastNumbers = { "bast_crop_enabled", "bast_crop_extrapolation", "bast_land_units", "bast_start_month",
            "bast_water_need_bp", "bast_establishment_labor_per_land", "bast_food_reserve_months", "bast_min_water_percent_to_plant" };
        static readonly string[] BastText = { "bast_locality", "bast_source_ref", "bast_process_basis", "bast_species", "bast_numeric_basis", "bast_harvest_months" };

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
            law.Text["aliases"] = "大明律|明律|大明律集解附例";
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
            var ramie = Source("naifu_ramie_process", "天工开物·乃服·夏服，苎麻处理",
                "https://www.shidianguji.com/book/7246308978584453155/chapter/1j4h97mzjpags_46", "technical_text",
                "苎麻段未指具体县区；不能以概述证明全国实际种植",
                "1637刊本的工艺参照，非逐县逐年的产量资料",
                "采剥、干燥、短浸析、漂纺织有先后与用水边界。",
                "非原棉；没有本包面积、月历、水工、产率。不可把久浸通用化。", 1637, 1637);
            ramie.Text["time_semantics"] = "publication_reference";
            ramie.Text["material_identity"] = "ramie_reference_not_raw_cotton";
            ramie.Text["verification"] = "online_primary_text_rechecked"; add(ramie);
            var banana = Source("naifu_fujian_banana_fiber", "天工开物·乃服·夏服，蕉纱",
                "https://www.shidianguji.com/book/7246308978584453155/chapter/1j4h97mzjpags_46", "technical_text",
                "闽中芭蕉皮纤维，不是苎麻的在地证明", "1637刊本的地方技术记述",
                "记闽中蕉皮析缉；须与苎麻、原棉分开。",
                "原文不支持把该蕉纱直接当成衣许可，也不提供产量。", 1637, 1637);
            banana.Text["time_semantics"] = "publication_reference";
            banana.Text["material_identity"] = "banana_fiber_not_this_ramie_or_cotton_recipe";
            banana.Text["garment_recipe_permission"] = "not_supported"; add(banana);
            var regionalBast = Source("minshu_fujian_bast_textiles", "何乔远闽书卷150·南产志，麻段",
                "https://www.shidianguji.com/book/NA02515/chapter/1m5rkrciqbr4q", "ming_regional_compilation",
                "福建；映射为southeast中的福建材料样区，非整个浙闽聚合区",
                "明代地方记述；所引段落未给逐年产额，确切成文年未由本段确定",
                "记闽中纤维用于夏布，支持本地纺织料参照。",
                "古名大麻/苎麻混称，不能锁现代植物种、田额或流通额。无全国定量。");
            regionalBast.Text["material_identity"] = "local_bast_fiber_historical_names;modern_species_unverified";
            regionalBast.Text["verification"] = "online_primary_text_rechecked"; add(regionalBast);
            var register = Source("ming_huidian_registers", "大明会典卷20，黄册与逐级核算",
                "https://www.shidianguji.com/book/CADAL02088024/chapter/1lddg8fcon7y8", "normative_compilation",
                "明制规范；不是各地方实际办理的统计", "条文跨期；1627–1644县年实效未逐项核见",
                "分别登记旧管、新收、开除、实在，逐级核算，田产推收过割；不得虚开。",
                "不证明当地已执行、不授权自动折银/缓征；成本、容量与延迟未标定。");
            register.Text["verification"] = "online_primary_normative_text_rechecked";
            register.Text["locator"] = "卷20，洪武二十四年册式、二十六年逐岁取勘及后续核查条文"; add(register);
            register.Text["aliases"] = "大明会典|明会典|大明会典卷之二十";
            add(Source("synthetic_local_registration", "本批合成地方登记复核", "", "synthetic_procedure",
                "本档有权地方机构", "按本档实际权限与办理时点", "供非明制沿用未核或未选试区的普通办理。",
                "不是历史执行事实，不转移税权，不生成收款。"));
            var maritime = Source("met_interwoven_globe", "The Met，Interwoven Globe，1500–1800",
                "https://www.metmuseum.org/exhibitions/listings/2013/interwoven-globe", "museum_synthesis",
                "亚洲、澳门周边中国南海岸、印度与跨洋织物交流；非三地航线表",
                "1500–1800的广域展览叙述，不是晚明每年贸易统计",
                "异地需求、商人网络和样式传播可影响织物制作与交换。",
                "三地金额、航线、运能、税率与银流全合成；不把陆路改称海路。", 1500, 1800);
            maritime.Text["locator"] = "Exhibition Overview; The Portuguese Trading World; Chinese Silk Exports";
            maritime.Text["verification"] = "museum_overview_rechecked"; add(maritime);
            var khorchin = Source("khorchin_1626_toru", "L. Munkh-Erdene，Joining törü，Central Asian Survey 29(3), 2010",
                "https://doi.org/10.1080/02634937.2010.526824", "academic_secondary_reference",
                "科尔沁及相关政治关系，不是整个草原的统一国库或辖地",
                "所引1626协议；不推出1627–1644每年的状态",
                "区分不同政治主体与协议背景。", "财政、兵力、地域面积与后续行动均未据此定标。", 1626, 1626);
            khorchin.Text["locator"] = "p.273; root supplied scoped page reference";
            khorchin.Text["verification"] = "scoped_reference_supplied;doi_not_independently_retrieved"; add(khorchin);
            var quake = Source("jieyang_1641_earthquake", "漳州市方志研究室，地震，2017-06-06",
                "https://zz.fjdsfzw.org.cn/2017-06-06/content_90701.html", "secondary_historical_reconstruction",
                "广东揭阳东；诏安、东山、云霄波及另列，不能外推全岭南", "1641-11-26（网页二手重建日期）",
                "揭阳东的一次地震时地记录，可支持局部有限物理风险输入。",
                "未核原震志；不定全岭南震度、设施损率或伤亡。史载震级不换算模型bp。", 1641, 1641);
            quake.Text["locator"] = "二、邻区辐射及本区强震，第（五）"; quake.Text["evidence_class"] = "secondary";
            quake.Text["aliases"] = "漳州史志地震|揭阳1641地震"; quake.Text["verification"] = "public_page_section_rechecked";
            quake.Text["calendar"] = "gregorian_date_as_secondary_reconstruction";
            quake.Text["reference_date"] = "1641-11-26"; quake.Text["reported_magnitude"] = "Ms5.7";
            quake.Text["reported_epicentral_intensity"] = "7度"; quake.Text["reported_neighbor_intensity"] = "诏安、东山、云霄4度";
            quake.Text["reported_depth"] = "约17公里;secondary_reconstruction_not_model_parameter";
            quake.Text["allowed_regions"] = "lingnan"; quake.Text["required_locality"] = "广东揭阳东材料样区";
            quake.Text["allowed_input_modes"] = "external_pressure"; quake.Text["allowed_channels"] = "infrastructure_shock_bp";
            quake.Numbers["allowed_input_first_year"] = 1641; quake.Numbers["allowed_input_last_year"] = 1641;
            quake.Numbers["allowed_input_first_month"] = 11; quake.Numbers["allowed_input_last_month"] = 11; add(quake);
            var syntheticPressure = Source("synthetic_physical_scenario", "明确合成物理情景接口", "", "synthetic_procedure",
                "显式配置的目标地区或流域", "必须配置有限模型时窗",
                "可用于独立机制反例，不作为史实。", "不能以未核灾害名生成历史强度或保证社会结局。");
            syntheticPressure.Text["allowed_regions"] = "*";
            syntheticPressure.Text["allowed_input_modes"] = "external_pressure,conditional_social"; add(syntheticPressure);
            syntheticPressure.Text["allowed_channels"] = "water_loss_bp,recharge_loss_bp,recharge_gain_bp,freeze_water_bp,infrastructure_shock_bp";
            foreach (var p in new[] { "jianghuai_drought", "beijing_transition", "northwest" })
            {
                var r = s["source/" + p];
                r.Text["allowed_regions"] = p == "jianghuai_drought" ? "jianghuai" : p == "beijing_transition" ? "shuntian" : "xian,shaanxi_frontier,shuntian";
                r.Text["allowed_input_modes"] = p == "jianghuai_drought" ? "external_pressure,conditional_social" : "comparison";
                r.Numbers["allowed_input_first_year"] = p == "jianghuai_drought" ? 1640 : 1644;
                r.Numbers["allowed_input_last_year"] = p == "jianghuai_drought" ? 1641 : 1644;
                if (p == "jianghuai_drought") r.Text["allowed_channels"] = "water_loss_bp,recharge_loss_bp";
            }
            foreach (var alias in new[] { "chen2024.chongzhen_drought", "palace_museum.beijing1644" })
            {
                var r = new Record(); r.Text["id"] = alias; r.Text["kind"] = "source_alias";
                r.Refs.Add(alias.StartsWith("chen2024", StringComparison.Ordinal) ? "jianghuai_drought" : "northwest");
                s.Add("alias/" + alias, r);
            }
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
                var localInputs = opening.HistoryTemplates.Where(t => t.Value.S("target") == r.Id).ToList();
                foreach (string declared in localInputs.SelectMany(t => t.Value.Refs))
                {
                    string source = Canonical(catalog, declared);
                    if (!history.Refs.Contains(source, StringComparer.Ordinal)) history.Refs.Add(source);
                }
                history.Text["configured_input_ids"] = String.Join(",", localInputs.Select(t => "input/" + t.Key));
                if (history.Refs.Count == 0) history.Text["classification"] = "no_local_historical_template";
                history.Text["control_changed_by_date"] = "false"; catalog.Add(history.S("id"), history);
                RegionalBindings(opening, r, catalog);
            }
            HistoryCrisis.Configure(opening);
            PopulationOpening.AddEvidence(opening,catalog);
            BuildingOpening.AddEvidence(opening,catalog);
            FreezeInputsAndResponsibilities(opening, catalog);
            CompleteSchema(catalog);
            opening.Evidence = catalog;
            opening.Metadata.Text["opening_evidence_version"] = Version;
            opening.Metadata.Text["opening_evidence_digest"] = WorldSave.Digest(catalog);
            opening.Metadata.Text["opening_evidence_archive_policy"] = "same_version_exact_resume;no_backfill_of_catalog_rights_or_balances_into_old_saves";
            opening.Metadata.Text["regional_evidence_materials"] = "raw_cotton_fiber != local_bast_fiber != banana_fiber;no_new_cross_region_bast_market";
            opening.Metadata.Text["regional_evidence_query_domains"] = "fiber,fiscal,office are explicit extensions; default six-domain query is preserved";
            opening.Metadata.Text["evidence_schema"] = "id,kind,Refs,evidence_class,region_scope,time_scope,locator,unit,quality_level,version;unknown is not zero";
        }

        static string Canonical(SortedDictionary<string, Record> catalog, string id)
        {
            if (catalog.TryGetValue("source/" + id, out var source) && source.S("kind") == "source") return id;
            if (catalog.TryGetValue("alias/" + id, out var alias) && alias.Refs.Count == 1 && catalog.ContainsKey("source/" + alias.Refs[0])) return alias.Refs[0];
            throw new ArgumentException("Unknown or broken source reference: " + id);
        }

        public static void ValidateHistoricalInput(Opening opening, string id, Record input)
        {
            ValidateHistoricalInput(opening, id, input, opening.Evidence);
            if (!opening.Evidence.TryGetValue("input/" + id, out var frozen) || frozen.S("definition_digest") != WorldSave.Digest(input))
                throw new ArgumentException("Historical input changed after catalogue freezing.");
        }

        static void ValidateHistoricalInput(Opening opening, string id, Record input, SortedDictionary<string, Record> catalog)
        {
            if (String.IsNullOrEmpty(id) || input == null || input.Refs.Count == 0) throw new ArgumentException("Historical input requires a stable identity and source.");
            foreach (string field in new[] { "input_version", "unit", "evidence_class", "mode", "target" })
                if (String.IsNullOrEmpty(input.S(field))) throw new ArgumentException("Missing historical-input field: " + field);
            foreach (string field in new[] { "start_year", "start_month", "end_year", "end_month" })
                if (!input.Numbers.ContainsKey(field)) throw new ArgumentException("Missing historical-input time: " + field);
            if (!opening.Regions.ContainsKey(input.S("target")) || input.N("start_month") < 1 || input.N("start_month") > 12 || input.N("end_month") < 1 || input.N("end_month") > 12 ||
                input.N("start_year") < 1627 || input.N("end_year") > 1644 ||
                input.N("start_year") * 12 + input.N("start_month") > input.N("end_year") * 12 + input.N("end_month")) throw new ArgumentException("Invalid historical-input place/time.");
            if (!new[] { "primary", "secondary", "inferred", "model_parameter", "synthetic", "unverified", "runtime_derived" }.Contains(input.S("evidence_class"), StringComparer.Ordinal))
                throw new ArgumentException("Unknown historical-input evidence class.");
            bool physical = input.S("mode") == "external_pressure";
            if (input.S("unit") != (physical ? "bp" : "observation")) throw new ArgumentException("Historical-input unit conflicts with its channel.");
            if (physical && (input.S("evidence_class") != "model_parameter" && input.S("evidence_class") != "synthetic"))
                throw new ArgumentException("Uncalibrated historical magnitude cannot be a primary numeric fact.");
            if (physical && (!input.Numbers.TryGetValue("value_bp", out var magnitude) || magnitude < 0 || magnitude > 10000)) throw new ArgumentException("Invalid pressure magnitude.");
            foreach (string declared in input.Refs)
            {
                string canonical = Canonical(catalog, declared); var source = catalog["source/" + canonical];
                if (!source.S("allowed_input_modes").Split(',').Contains(input.S("mode"), StringComparer.Ordinal)) throw new ArgumentException("Source does not support this input mechanism.");
                if (physical && !source.S("allowed_channels").Split(',').Contains(input.S("channel"), StringComparer.Ordinal)) throw new ArgumentException("Source does not support this physical risk channel.");
                if (source.S("allowed_regions") != "*" && !source.S("allowed_regions").Split(',').Contains(input.S("target"), StringComparer.Ordinal)) throw new ArgumentException("Historical-input region conflicts with source scope.");
                if (source.Numbers.ContainsKey("allowed_input_first_year") && (input.N("start_year") < source.N("allowed_input_first_year") || input.N("end_year") > source.N("allowed_input_last_year")))
                    throw new ArgumentException("Historical-input chronology conflicts with its scoped reference.");
                if (source.Text.ContainsKey("required_locality") && input.S("locality") != source.S("required_locality"))
                    throw new ArgumentException("Historical input cannot erase its documented subregional boundary.");
                if (source.Numbers.ContainsKey("allowed_input_first_month") &&
                    (input.N("start_month") != source.N("allowed_input_first_month") || input.N("end_month") != source.N("allowed_input_last_month")))
                    throw new ArgumentException("Historical-input model month conflicts with the scoped reconstructed date.");
                if (input.S("channel") == "infrastructure_shock_bp" && source.S("id") == "jieyang_1641_earthquake" &&
                    (input.S("calendar") != "model_month_aligned_to_gregorian_month;not_lunisolar_conversion" ||
                     input.N("synthetic_sample_asset_share_bp") < 1 || input.N("synthetic_sample_asset_share_bp") > 10000 ||
                     input.N("synthetic_vulnerability_bp") < 1 || input.N("synthetic_vulnerability_bp") > 10000 ||
                     input.N("value_bp") != input.N("synthetic_sample_asset_share_bp") * input.N("synthetic_vulnerability_bp") / 10000))
                    throw new ArgumentException("Local earthquake exposure needs separate synthetic share/vulnerability and explicit calendar alignment.");
                if (physical && source.S("material_kind") != "synthetic_procedure" &&
                    (!source.Numbers.ContainsKey("source_year_first") || input.N("start_year") < source.N("source_year_first") || input.N("end_year") > source.N("source_year_last")))
                    throw new ArgumentException("Historical-input time conflicts with documented pressure window.");
            }
        }

        static void FreezeInputsAndResponsibilities(Opening opening, SortedDictionary<string, Record> catalog)
        {
            var aggregate = new Record(); aggregate.Text["id"] = "parameter/aggregate_opening"; aggregate.Text["kind"] = "model_parameter";
            aggregate.Text["evidence_class"] = "model_parameter"; aggregate.Text["region_scope"] = "all_configured_opening_accounts_and_networks";
            aggregate.Text["time_scope"] = "selected_opening_only;not_a_yearly_historical_dataset";
            aggregate.Text["unit"] = "synthetic_stock_capacity_labor_and_model_time_units"; aggregate.Text["quality_level"] = "uncalibrated_scenario_values";
            aggregate.Text["applies_to"] = "Routes,Polities,PrivateHolders,Basins,private:accounts,unfitted_region_parameters";
            aggregate.Text["numeric_historical_status"] = "unknown";
            aggregate.Text["locator"] = "Geography.Create/OpeningRows and declared opening configuration;not_a_primary_document";
            aggregate.Numbers["selected_opening_year"] = opening.StartYear; aggregate.Numbers["selected_opening_month"] = opening.StartMonth;
            catalog.Add(aggregate.S("id"), aggregate);
            var physicalInputs = new List<Record>();
            foreach (var p in opening.HistoryTemplates)
            {
                ValidateHistoricalInput(opening, p.Key, p.Value, catalog);
                if (p.Value.S("mode") == "external_pressure")
                {
                    var t = p.Value; long start = t.N("start_year") * 12 + t.N("start_month"), end = t.N("end_year") * 12 + t.N("end_month");
                    foreach (var other in physicalInputs.Where(o => o.S("effect_group") == t.S("effect_group")))
                        if (start <= other.N("end_year") * 12 + other.N("end_month") && other.N("start_year") * 12 + other.N("start_month") <= end &&
                            (other.S("channel") != t.S("channel") || other.S("physics_target", other.S("target")) == t.S("physics_target", t.S("target")) && other.N("value_bp") != t.N("value_bp")))
                            throw new ArgumentException("One physical source cannot stack overlapping channels or conflicting magnitudes.");
                    physicalInputs.Add(t);
                }
                var row = Copy(p.Value); row.Text["id"] = "input/" + p.Key; row.Text["kind"] = "historical_input";
                row.Text["definition_digest"] = WorldSave.Digest(p.Value);
                row.Text["region_scope"] = row.S("target"); row.Text["time_scope"] = "explicit_model_window;source_scope_validated";
                row.Text["declared_source_refs"] = String.Join(",", row.Refs);
                row.Refs = row.Refs.Select(id => Canonical(catalog, id)).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
                row.Text["source_locators"] = String.Join("; ", row.Refs.Select(id => id + ":" + catalog["source/" + id].S("locator", catalog["source/" + id].S("url", "source/" + id))));
                row.Text["locator"] = row.S("source_locators");
                catalog.Add(row.S("id"), row);
            }
            foreach (string id in opening.HistoryTemplates.Keys)
            {
                var row = new Record(); row.Text["id"] = "parameter/history_input/" + id + "/enabled";
                row.Text["kind"] = "model_parameter"; row.Text["evidence_class"] = "model_parameter";
                row.Text["applies_to"] = "input/" + id; row.Text["region_scope"] = opening.HistoryTemplates[id].S("target");
                row.Text["time_scope"] = "explicit_model_input_switch;not_a_historical_fact"; row.Text["unit"] = "boolean";
                row.Text["quality_level"] = "synthetic_control_default;WorldOptions_records_overrides"; row.Numbers["default_enabled"] = 1;
                catalog.Add(row.S("id"), row);
            }
            foreach (var p in HistoryCrisis.DefaultPolicy().Numbers)
            {
                var row = new Record(); row.Text["id"] = "parameter/history_crisis/" + p.Key; row.Text["kind"] = "model_parameter";
                row.Text["evidence_class"] = "model_parameter"; row.Text["region_scope"] = "all_configured_regions";
                row.Text["unit"] = p.Key.EndsWith("_bp", StringComparison.Ordinal) ? "bp" : p.Key == "monitor_enabled" ? "boolean" : "model_month";
                row.Text["time_scope"] = "runtime_rule;not_historical_chronology"; row.Text["quality_level"] = "synthetic_unfitted";
                row.Numbers["configured_value"] = opening.Metadata.N("history_crisis/" + p.Key); catalog.Add(row.S("id"), row);
            }
            foreach (string hazard in new[] { "flood", "storm", "cold", "earthquake", "physical_damage" })
            {
                var row = new Record(); row.Text["id"] = "input_gap/" + hazard; row.Text["kind"] = "input_gap";
                row.Text["evidence_class"] = "unverified"; row.Text["region_scope"] = "unknown"; row.Text["time_scope"] = "unknown";
                row.Text["unit"] = "unknown"; row.Text["quality_level"] = "unverified_no_automatic_event";
                var configured = opening.HistoryTemplates.Where(t => t.Value.S("hazard") == hazard).ToList();
                row.Text["status"] = configured.Count == 0 ? "not_configured;requires_scoped_source_or_explicit_synthetic_scenario" : "scoped_input_present;other_places_times_and_magnitudes_unknown";
                row.Text["configured_input_ids"] = String.Join(",", configured.Select(t => "input/" + t.Key));
                catalog.Add(row.S("id"), row);
            }
            string[] ids = { "geography", "climate", "land_water", "population_household", "food", "health", "primary_production", "industry_city", "technology", "education_office", "social_culture", "market_credit", "money_trade", "logistics", "government_justice", "fiscal_recovery", "defense_supply", "polity_diplomacy", "displacement_order", "information_history" };
            var references = new Dictionary<string, string[]>(StringComparer.Ordinal) {
                ["climate"] = new[] { "jianghuai_drought", "jieyang_1641_earthquake" }, ["land_water"] = new[] { "crop_water", "xiuning_tenancy_transcription" },
                ["primary_production"] = new[] { "naifu_cotton_process", "naifu_ramie_process", "minshu_fujian_bast_textiles" },
                ["market_credit"] = new[] { "chen_jiru_seasonal_credit" }, ["money_trade"] = new[] { "met_interwoven_globe" },
                ["logistics"] = new[] { "grain_carriage" }, ["government_justice"] = new[] { "ming_law_normative", "ming_huidian_registers" },
                ["fiscal_recovery"] = new[] { "ming_huidian_registers" }, ["polity_diplomacy"] = new[] { "khorchin_1626_toru" },
                ["information_history"] = new[] { "jianghuai_drought", "beijing_transition" } };
            for (int n = 0; n < ids.Length; n++)
            {
                string id = ids[n]; var row = new Record(); row.Text["id"] = "responsibility/" + id; row.Text["kind"] = "responsibility";
                row.Numbers["ordinal"] = n + 1; row.Text["responsibility"] = id; row.Text["evidence_class"] = "inferred";
                row.Text["implementation_status"] = opening.Metadata.S("responsibility_status/" + id, id == "defense_supply" ? "unconnected_at_92fb449_baseline" : "partial_at_92fb449_baseline");
                row.Text["verification_status"] = "catalogue_does_not_certify_full_scope_or_integration";
                row.Text["historical_calibration_status"] = "pending"; row.Text["region_scope"] = "configured_regions_with_explicit_unknowns";
                row.Text["time_scope"] = "declared_opening_and_rule_version"; row.Text["unit"] = "coverage_status_not_percentage";
                if (references.TryGetValue(id, out var sources)) row.Refs.AddRange(sources);
                catalog.Add(row.S("id"), row);
            }
        }

        static void CompleteSchema(SortedDictionary<string, Record> catalog)
        {
            foreach (var p in catalog)
            {
                var r = p.Value; r.Text["version"] = Version;
                if (!r.Text.ContainsKey("evidence_class"))
                    r.Text["evidence_class"] = r.S("kind") == "source" ?
                        r.S("material_kind") == "synthetic_procedure" ? "synthetic" :
                        r.S("material_kind") == "historical_reconstruction" ? "inferred" :
                        r.S("material_kind").Contains("secondary") || r.S("material_kind").StartsWith("museum_", StringComparison.Ordinal) && r.S("material_kind") != "museum_object_transcription" ? "secondary" : "primary" :
                        r.S("kind") == "binding" ? "model_parameter" : "inferred";
                if (!r.Text.ContainsKey("region_scope")) r.Text["region_scope"] = r.S("region", r.S("material_place", "explicit_reference_scope"));
                if (!r.Text.ContainsKey("time_scope")) r.Text["time_scope"] = r.S("material_time", "model_year_window;not_yearly_historical_values");
                if (!r.Text.ContainsKey("calendar")) r.Text["calendar"] = r.S("kind") == "historical_input" ? "model_month;reference_calendar_separate" : "source_original_or_not_applicable;no_implicit_conversion";
                if (!r.Text.ContainsKey("unit")) r.Text["unit"] = "qualitative_no_calibrated_quantity";
                if (!r.Text.ContainsKey("quality_level")) r.Text["quality_level"] = r.S("material_kind") == "secondary_transcription" ? "secondary_original_not_examined" : "mechanism_reference_not_numeric_calibration";
                if (String.IsNullOrEmpty(r.S("locator"))) r.Text["locator"] = String.IsNullOrEmpty(r.S("url")) ? "rule_or_binding_identity:" + p.Key : r.S("url");
                foreach (string source in r.Refs) Canonical(catalog, source);
            }
        }

        static void RegionalBindings(Opening opening, RegionSpec r, SortedDictionary<string, Record> catalog)
        {
            Boolean(r, "bast_crop_enabled"); Boolean(r, "bast_crop_extrapolation"); Boolean(r, "dues_register_enabled");
            if (!r.Numbers.ContainsKey("bast_crop_enabled")) r.Numbers["bast_crop_enabled"] = 0;
            if (!r.Numbers.ContainsKey("bast_crop_extrapolation")) r.Numbers["bast_crop_extrapolation"] = 0;
            bool enabled = r.N("bast_crop_enabled") == 1, extrapolate = r.N("bast_crop_extrapolation") == 1;
            if (enabled)
            {
                if (r.S("bast_species") != "synthetic_ramie_reference" || r.S("bast_process_basis") != "naifu_ramie_process" || r.S("bast_numeric_basis") != "synthetic")
                    throw new ArgumentException("A configured bast crop needs an explicit synthetic ramie process, not raw cotton or banana fiber.");
                if (extrapolate && r.S("bast_source_ref") != "minshu_fujian_bast_textiles" && r.S("bast_source_ref") != "explicit_synthetic_extrapolation" && r.S("bast_source_ref") != "unknown")
                    throw new ArgumentException("Explicit extrapolation is not permission to relabel cotton or banana as a ramie source.");
                if (!extrapolate && (r.Id != "southeast" || r.S("bast_locality") != Fujian || r.S("bast_source_ref") != "minshu_fujian_bast_textiles"))
                    throw new ArgumentException("Local bast reference is limited to the Fujian material sample; other origins need explicit extrapolation.");
            }
            var fiber = Binding(r, "fiber", enabled ? extrapolate ? "explicit_synthetic_extrapolation" : "local_subregion_material_reference" : "uncalibrated_not_enabled",
                "福建材料样区的地方纤维参照与通用苎工艺分列；现代种仅合成工艺参照。", "naifu_ramie_process");
            if (r.Id == "southeast" || enabled && r.S("bast_source_ref") == "minshu_fujian_bast_textiles") fiber.Refs.Add("minshu_fujian_bast_textiles");
            if (r.Id == "southeast") fiber.Refs.Add("naifu_fujian_banana_fiber");
            fiber.Text["raw_cotton_equivalent"] = "false"; fiber.Text["banana_recipe_equivalent"] = "false";
            fiber.Text["zero_means"] = "scenario_not_enabled_or_no_assigned_stock;not_historical_absence";
            fiber.Text["historical_bast_area_status"] = "unknown"; fiber.Text["historical_bast_yield_status"] = "unknown";
            fiber.Text["historical_bast_stock_status"] = "unknown";
            fiber.Text["physical_market_scope"] = "local_crop_and_processing_only;no_bast_cross_region_market";
            foreach (string key in BastNumbers)
                if (r.Numbers.TryGetValue(key, out var number)) fiber.Numbers["configured_" + key] = number;
                else fiber.Text[key + "_status"] = "not_configured";
            foreach (string key in BastText)
                if (r.Text.TryGetValue(key, out var text)) fiber.Text["configured_" + key] = text;
                else fiber.Text[key + "_status"] = "not_configured";
            catalog.Add(fiber.S("id"), fiber);
            if (!r.Numbers.ContainsKey("dues_register_enabled")) r.Numbers["dues_register_enabled"] = r.Id == "songjiang" || r.Id == "nanjing" ? 1 : 0;
            if (!r.Numbers.ContainsKey("dues_register_first_year")) r.Numbers["dues_register_first_year"] = 1627;
            if (!r.Numbers.ContainsKey("dues_register_last_year")) r.Numbers["dues_register_last_year"] = 1644;
            if (r.N("dues_register_first_year") < 1627 || r.N("dues_register_last_year") > 1644 || r.N("dues_register_last_year") < r.N("dues_register_first_year"))
                throw new ArgumentException("Invalid synthetic dues-register application window.");
            r.Text["dues_register_basis"] = "ming_huidian_registers";
            r.Text["dues_register_window_classification"] = "synthetic_model_window;local_historical_execution_date_unknown";
            foreach (string domain in new[] { "fiscal", "office" })
            {
                var b = Binding(r, domain, r.N("dues_register_enabled") == 1 ? "normative_reference_synthetic_local_trial" : "not_selected_synthetic_local_procedure",
                    "明制规范不等于地方实效；只有本档实际明双权和有权办理可用该参照。", "ming_huidian_registers", "synthetic_local_registration");
                b.Numbers["configured_dues_register_enabled"] = r.N("dues_register_enabled");
                b.Numbers["configured_dues_register_first_year"] = r.N("dues_register_first_year");
                b.Numbers["configured_dues_register_last_year"] = r.N("dues_register_last_year");
                b.Text["dues_register_basis"] = r.S("dues_register_basis");
                b.Text["window_classification"] = r.S("dues_register_window_classification");
                b.Text["local_execution_status"] = "unverified"; b.Text["historical_conversion_rate_status"] = "unknown";
                b.Text["remission_permission_from_source"] = "not_granted";
                b.Text["zero_means"] = "scenario_not_selected;not_historical_absence";
                catalog.Add(b.S("id"), b);
            }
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
            foreach (var domain in RegionalDomains)
                if (!opening.Evidence.ContainsKey("binding/" + region + "/" + domain)) throw new InvalidOperationException("Incomplete regional evidence.");
            var r = opening.Regions[region]; var credit = opening.Evidence["binding/" + region + "/credit"];
            if (!r.Numbers.TryGetValue("seasonal_working_credit_allowed", out var allowed) || allowed != credit.N("scenario_seasonal_option") ||
                r.N("seasonal_working_credit_extrapolation") != credit.N("scenario_explicit_extrapolation") ||
                r.S("cotton_process_basis") != opening.Evidence["binding/" + region + "/cotton"].S("cotton_process_basis"))
                throw new InvalidOperationException("Scenario choices changed after evidence freezing; rebuild the opening explicitly.");
            var fiber = opening.Evidence["binding/" + region + "/fiber"];
            foreach (string key in BastNumbers)
                if (r.Numbers.TryGetValue(key, out var n) != fiber.Numbers.TryGetValue("configured_" + key, out var frozen) || n != frozen)
                    throw new InvalidOperationException("Bast scenario changed after evidence freezing.");
            foreach (string key in BastText)
                if (r.Text.TryGetValue(key, out var text) != fiber.Text.TryGetValue("configured_" + key, out var frozen) || text != frozen)
                    throw new InvalidOperationException("Bast identity changed after evidence freezing.");
            var fiscal = opening.Evidence["binding/" + region + "/fiscal"];
            foreach (string key in new[] { "dues_register_enabled", "dues_register_first_year", "dues_register_last_year" })
                if (!r.Numbers.TryGetValue(key, out var n) || n != fiscal.N("configured_" + key)) throw new InvalidOperationException("Register scenario changed after freezing.");
            if (r.S("dues_register_basis") != fiscal.S("dues_register_basis")) throw new InvalidOperationException("Register source changed after freezing.");
        }

        public static List<Record> Query(Opening opening, string region, int year, string domain = "")
        {
            // Developer/research view of the frozen catalogue, never an actor's
            // inbox. A future publication is not made known to world subjects.
            Validate(opening, region, year);
            bool buildingDomain = domain.StartsWith("asset/", StringComparison.Ordinal) &&
                BuildingOpening.Families.Contains(domain.Substring(5), StringComparer.Ordinal) &&
                opening.Evidence.ContainsKey("binding/"+region+"/"+domain);
            if (domain != "" && !buildingDomain && !Domains.Concat(RegionalDomains).Contains(domain, StringComparer.Ordinal))
                throw new ArgumentException("Unknown evidence domain.");
            var result = new SortedDictionary<string, Record>(StringComparer.Ordinal);
            foreach (var name in domain == "" ? Domains : new[] { domain })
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

        // V5 chooses the scenario at opening. Later periods use its institutions
        // subject to current authority, funding and each instrument's own term.
        internal static int ScenarioYear(MonthInput input) =>
            Continuity.SeasonalWindow.Enabled(input) ? input.Opening.StartYear : input.Year;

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

        public static bool BastCropAllowed(Opening opening, string region, int year)
        {
            Validate(opening, region, year);
            return opening.Regions[region].N("bast_crop_enabled") == 1;
        }

        public static bool DuesRegisterApplicable(Opening opening, string region, int year, string controller, string legalPolity)
        {
            Validate(opening, region, opening.StartYear);
            var r = opening.Regions[region];
            return r.N("dues_register_enabled") == 1 && year >= r.N("dues_register_first_year") && year <= r.N("dues_register_last_year") &&
                controller == "ming" && legalPolity == "ming";
        }

        public static string RegisterBasis(Opening opening, string region, string controller, string legalPolity)
        {
            return DuesRegisterApplicable(opening, region, opening.StartYear, controller, legalPolity) ? "ming_huidian_registers" : "synthetic_local_registration";
        }
    }
}
