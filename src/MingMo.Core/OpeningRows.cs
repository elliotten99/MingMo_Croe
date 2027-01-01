// Versioned synthetic opening data, transcribed from the frozen aggregate reference.
namespace MingMo.Core
{
    internal static class OpeningRows
    {
        internal static void Populate(Opening o)
        {
            Geography.Region(o, "suzhou", "苏州府", "taihu", 230, 217, 101, 396, 50, 24, 48, 24, 300, new int[]{2, 3, 4, 5, 6, 7, 8, 9, 10}, new int[]{5, 10}, 2, "design_focus");
            Geography.Social(o.Regions["suzhou"], 2300, 120, 3, 1, 3, 3, 4, 1500, 1000, "training_first");
            Geography.Region(o, "songjiang", "松江府", "taihu", 205, 171, 105, 252, 45, 23, 46, 23, 300, new int[]{2, 3, 4, 5, 6, 7, 8, 9, 10}, new int[]{5, 10}, 2, "design_focus");
            Geography.Social(o.Regions["songjiang"], 2500, 150, 3, 1, 3, 3, 4, 1200, 1000, "care_first");
            Geography.Region(o, "nanjing", "南京及南直隶其余南部", "lower_yangzi", 298, 230, 140, 480, 63, 28, 56, 28, 300, new int[]{2, 3, 4, 5, 6, 7, 8, 9, 10}, new int[]{5, 10}, 2, "coarse_background");
            Geography.Social(o.Regions["nanjing"], 2300, 120, 4, 1, 4, 3, 4, 1500, 1000, "training_first");
            Geography.Region(o, "jianghuai", "江淮运道腹地", "huai_lower", 276, 287, 66, 624, 58, 27, 54, 27, 300, new int[]{2, 3, 4, 5, 6, 7, 8, 9}, new int[]{6, 9}, 2, "coarse_background");
            Geography.Social(o.Regions["jianghuai"], 2500, 150, 4, 1, 4, 4, 4, 1200, 1000, "care_first");
            Geography.Region(o, "xian", "西安府", "wei", 188, 119, 67, 192, 43, 22, 44, 22, 300, new int[]{3, 4, 5, 6, 7, 8, 9, 10}, new int[]{6, 10}, 2, "design_focus");
            Geography.Social(o.Regions["xian"], 2300, 120, 2, 1, 3, 4, 4, 1500, 1000, "training_first");
            Geography.Region(o, "shaanxi_frontier", "陕西其余及西北边区", "upper_yellow", 174, 77, 39, 198, 37, 21, 42, 21, 300, new int[]{3, 4, 5, 6, 7, 8, 9, 10}, new int[]{6, 10}, 2, "design_focus");
            Geography.Social(o.Regions["shaanxi_frontier"], 2500, 150, 2, 1, 2, 4, 4, 1200, 1000, "care_first");
            Geography.Region(o, "central_plains", "中原河南", "middle_yellow", 282, 127, 71, 396, 60, 27, 54, 27, 300, new int[]{2, 3, 4, 5, 6, 7, 8, 9}, new int[]{6, 9}, 2, "design_focus");
            Geography.Social(o.Regions["central_plains"], 2300, 120, 4, 1, 4, 4, 4, 1500, 1000, "training_first");
            Geography.Region(o, "shuntian", "顺天府", "hai", 248, 71, 144, 210, 54, 25, 50, 25, 300, new int[]{3, 4, 5, 6, 7, 8, 9, 10}, new int[]{6, 10}, 2, "design_focus");
            Geography.Social(o.Regions["shuntian"], 2300, 120, 3, 1, 4, 4, 4, 1500, 1000, "training_first");
            Geography.Region(o, "north_china", "其余北直隶及山东", "lower_yellow", 310, 226, 82, 552, 68, 29, 58, 29, 300, new int[]{2, 3, 4, 5, 6, 7, 8, 9}, new int[]{6, 9}, 2, "coarse_background");
            Geography.Social(o.Regions["north_china"], 2300, 120, 4, 1, 5, 4, 4, 1500, 1000, "training_first");
            Geography.Region(o, "shanxi", "山西", "fen", 173, 118, 54, 276, 37, 21, 42, 21, 300, new int[]{3, 4, 5, 6, 7, 8, 9, 10}, new int[]{6, 10}, 2, "coarse_background");
            Geography.Social(o.Regions["shanxi"], 2300, 120, 2, 1, 2, 4, 4, 1500, 1000, "training_first");
            Geography.Region(o, "liaodong", "辽东边镇走廊", "liao", 161, 57, 55, 138, 36, 20, 40, 20, 300, new int[]{3, 4, 5, 6, 7, 8, 9, 10}, new int[]{6, 10}, 2, "design_focus");
            Geography.Social(o.Regions["liaodong"], 2300, 120, 2, 1, 2, 4, 4, 1500, 1000, "training_first");
            Geography.Region(o, "later_jin", "辽东东北腹地", "liao", 209, 172, 81, 384, 46, 23, 46, 23, 300, new int[]{3, 4, 5, 6, 7, 8, 9, 10}, new int[]{6, 10}, 2, "coarse_background");
            Geography.Social(o.Regions["later_jin"], 2300, 120, 3, 1, 3, 4, 4, 1500, 1000, "training_first");
            Geography.Region(o, "southeast", "浙江福建", "coast", 224, 166, 130, 232, 48, 24, 48, 24, 300, new int[]{1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11}, new int[]{4, 7, 11}, 2, "coarse_background");
            Geography.Social(o.Regions["southeast"], 2300, 120, 3, 1, 3, 3, 4, 1500, 1000, "training_first");
            var fujian=o.Regions["southeast"];
            PlantMaterials.Configure(fujian,6,3,new[]{6,9},"minshu_fujian_bast_textiles","福建材料样区");
            fujian.BastFiber=4;
            Geography.Region(o, "middle_yangtze", "湖广江西", "middle_yangzi", 340, 270, 72, 452, 72, 30, 60, 30, 300, new int[]{1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11}, new int[]{4, 7, 11}, 2, "coarse_background");
            Geography.Social(o.Regions["middle_yangtze"], 2500, 150, 5, 1, 5, 3, 4, 1200, 1000, "care_first");
            Geography.Region(o, "sichuan", "四川", "upper_yangzi", 278, 226, 65, 368, 58, 27, 54, 27, 300, new int[]{1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11}, new int[]{4, 7, 11}, 2, "coarse_background");
            Geography.Social(o.Regions["sichuan"], 2300, 120, 4, 1, 4, 3, 4, 1500, 1000, "training_first");
            Geography.Region(o, "southwest", "云南贵州", "southwest", 158, 116, 43, 164, 35, 20, 40, 20, 300, new int[]{1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11}, new int[]{4, 7, 11}, 2, "coarse_background");
            Geography.Social(o.Regions["southwest"], 2500, 150, 2, 1, 2, 3, 4, 1200, 1000, "care_first");
            Geography.Region(o, "lingnan", "两广", "pearl", 223, 192, 77, 256, 48, 24, 48, 24, 300, new int[]{1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11}, new int[]{4, 7, 11}, 2, "coarse_background");
            Geography.Social(o.Regions["lingnan"], 2500, 150, 3, 1, 3, 3, 4, 1200, 1000, "care_first");
            Geography.Region(o, "steppe", "北方草原诸部汇总", "steppe", 113, 95, 48, 156, 25, 18, 36, 18, 300, new int[]{3, 4, 5, 6, 7, 8, 9, 10}, new int[]{6, 10}, 2, "coarse_background");
            Geography.Social(o.Regions["steppe"], 2500, 150, 2, 1, 2, 4, 4, 1200, 1000, "care_first");
            Geography.Region(o, "joseon", "朝鲜", "peninsula", 205, 179, 74, 348, 45, 23, 46, 23, 300, new int[]{2, 3, 4, 5, 6, 7, 8, 9}, new int[]{6, 9}, 2, "coarse_background");
            Geography.Social(o.Regions["joseon"], 2500, 150, 3, 1, 3, 4, 4, 1200, 1000, "care_first");
            Geography.Basin(o, "coast", 72, 144, 48, 300, "", 4, new long[]{20, 19, 22, 25, 29, 32, 35, 34, 29, 25, 21, 20});
            Geography.Basin(o, "fen", 63, 126, 42, 300, "middle_yellow", 3, new long[]{17, 17, 20, 22, 25, 28, 31, 30, 26, 22, 19, 18});
            Geography.Basin(o, "hai", 75, 150, 50, 300, "", 4, new long[]{21, 20, 23, 26, 30, 33, 36, 36, 30, 26, 22, 21});
            Geography.Basin(o, "huai_lower", 81, 162, 54, 300, "", 4, new long[]{23, 22, 25, 29, 33, 36, 39, 38, 33, 28, 24, 23});
            Geography.Basin(o, "liao", 129, 258, 86, 300, "", 7, new long[]{36, 35, 41, 46, 52, 58, 63, 62, 53, 45, 39, 37});
            Geography.Basin(o, "lower_yangzi", 84, 168, 56, 300, "", 4, new long[]{23, 23, 26, 30, 34, 37, 41, 40, 34, 29, 25, 24});
            Geography.Basin(o, "lower_yellow", 87, 174, 58, 300, "", 4, new long[]{24, 24, 27, 31, 35, 39, 42, 41, 35, 30, 26, 25});
            Geography.Basin(o, "middle_yangzi", 90, 180, 60, 300, "lower_yangzi", 5, new long[]{25, 24, 28, 32, 36, 40, 44, 43, 37, 32, 27, 25});
            Geography.Basin(o, "middle_yellow", 81, 162, 54, 300, "lower_yellow", 4, new long[]{23, 22, 25, 29, 33, 36, 39, 38, 33, 28, 24, 23});
            Geography.Basin(o, "pearl", 72, 144, 48, 300, "", 4, new long[]{20, 19, 22, 25, 29, 32, 35, 34, 29, 25, 21, 20});
            Geography.Basin(o, "peninsula", 69, 138, 46, 300, "", 3, new long[]{19, 19, 21, 24, 28, 31, 33, 33, 28, 24, 20, 19});
            Geography.Basin(o, "southwest", 60, 120, 40, 300, "", 3, new long[]{17, 16, 19, 21, 24, 27, 29, 28, 24, 21, 18, 17});
            Geography.Basin(o, "steppe", 54, 108, 36, 300, "", 3, new long[]{15, 14, 17, 19, 22, 24, 26, 25, 22, 19, 16, 15});
            Geography.Basin(o, "taihu", 141, 282, 94, 300, "lower_yangzi", 7, new long[]{40, 38, 44, 50, 57, 63, 69, 67, 58, 50, 42, 40});
            Geography.Basin(o, "upper_yangzi", 81, 162, 54, 300, "middle_yangzi", 4, new long[]{23, 22, 25, 29, 33, 36, 39, 38, 33, 28, 24, 23});
            Geography.Basin(o, "upper_yellow", 63, 126, 42, 300, "middle_yellow", 3, new long[]{17, 17, 20, 22, 25, 28, 31, 30, 26, 22, 19, 18});
            Geography.Basin(o, "wei", 66, 132, 44, 300, "middle_yellow", 3, new long[]{18, 18, 21, 23, 27, 29, 32, 31, 27, 23, 20, 19});
            Geography.Connect(o, "suzhou", "songjiang", 29, 2);
            Geography.Connect(o, "suzhou", "nanjing", 31, 3);
            Geography.Connect(o, "songjiang", "southeast", 23, 4);
            Geography.Connect(o, "songjiang", "jianghuai", 20, 5);
            Geography.Connect(o, "suzhou", "jianghuai", 30, 4);
            Geography.Connect(o, "nanjing", "jianghuai", 32, 3);
            Geography.Connect(o, "nanjing", "middle_yangtze", 27, 7);
            Geography.Connect(o, "jianghuai", "north_china", 33, 9);
            Geography.Connect(o, "jianghuai", "shuntian", 25, 12);
            Geography.Connect(o, "jianghuai", "central_plains", 26, 6);
            Geography.Connect(o, "north_china", "shuntian", 26, 4);
            Geography.Connect(o, "north_china", "central_plains", 20, 6);
            Geography.Connect(o, "xian", "central_plains", 17, 8);
            Geography.Connect(o, "xian", "shaanxi_frontier", 13, 5);
            Geography.Connect(o, "shaanxi_frontier", "shanxi", 12, 6);
            Geography.Connect(o, "shanxi", "central_plains", 16, 5);
            Geography.Connect(o, "shanxi", "shuntian", 13, 7);
            Geography.Connect(o, "shanxi", "steppe", 10, 7);
            Geography.Connect(o, "shuntian", "liaodong", 15, 9);
            Geography.Connect(o, "shuntian", "steppe", 11, 7);
            Geography.Connect(o, "liaodong", "later_jin", 16, 5);
            Geography.Connect(o, "liaodong", "joseon", 11, 8);
            Geography.Connect(o, "later_jin", "joseon", 16, 7);
            Geography.Connect(o, "later_jin", "steppe", 12, 7);
            Geography.Connect(o, "middle_yangtze", "central_plains", 20, 6);
            Geography.Connect(o, "middle_yangtze", "sichuan", 19, 10);
            Geography.Connect(o, "middle_yangtze", "southeast", 24, 7);
            Geography.Connect(o, "middle_yangtze", "lingnan", 15, 9);
            Geography.Connect(o, "sichuan", "xian", 10, 12);
            Geography.Connect(o, "sichuan", "southwest", 11, 9);
            Geography.Connect(o, "southwest", "lingnan", 12, 10);
            Geography.Connect(o, "lingnan", "southeast", 18, 7);
            if (o.StartYear == 1627)
            {
                Geography.Polity(o, "ming", "明廷", "shuntian", 104, true, "", 12, 8, 3, 3, 3, "hold_districts", 2);
                Geography.Polity(o, "later_jin", "后金", "later_jin", 86, true, "", 9, 9, 2, 3, 5, "seek_commissions", 1);
                Geography.Polity(o, "northwest", "西北结社", "shaanxi_frontier", 0, false, "", 5, 8, 2, 2, 5, "seek_commissions", 1);
                Geography.Polity(o, "southern_court", "南京明廷", "nanjing", 0, false, "ming", 8, 7, 2, 3, 4, "keep_partners", 2);
                Geography.Polity(o, "joseon", "朝鲜", "joseon", 63, true, "", 18, 5, 2, 3, 3, "keep_partners", 3);
                Geography.Polity(o, "steppe", "草原诸部（合成汇总）", "steppe", 58, true, "", 7, 6, 2, 2, 4, "keep_partners", 1);
                Geography.Office(o, "suzhou", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "songjiang", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "nanjing", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "jianghuai", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "xian", "ming", "ming", new string[]{"ming", "northwest"});
                Geography.Office(o, "shaanxi_frontier", "ming", "ming", new string[]{"ming", "northwest"});
                Geography.Office(o, "central_plains", "ming", "ming", new string[]{"ming", "northwest"});
                Geography.Office(o, "shuntian", "ming", "ming", new string[]{"later_jin", "ming"});
                Geography.Office(o, "north_china", "ming", "ming", new string[]{"later_jin", "ming"});
                Geography.Office(o, "shanxi", "ming", "ming", new string[]{"ming", "northwest", "steppe"});
                Geography.Office(o, "liaodong", "ming", "ming", new string[]{"later_jin", "ming"});
                Geography.Office(o, "later_jin", "later_jin", "later_jin", new string[]{"later_jin", "ming"});
                Geography.Office(o, "southeast", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "middle_yangtze", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "sichuan", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "southwest", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "lingnan", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "steppe", "steppe", "steppe", new string[]{"steppe"});
                Geography.Office(o, "joseon", "joseon", "joseon", new string[]{"joseon"});
            }
            else if (o.StartYear <= 1636)
            {
                Geography.Polity(o, "ming", "明廷", "shuntian", 104, true, "", 12, 8, 3, 3, 3, "hold_districts", 2);
                Geography.Polity(o, "later_jin", "后金", "later_jin", 86, true, "", 9, 9, 2, 3, 5, "seek_commissions", 1);
                Geography.Polity(o, "northwest", "西北结社", "shaanxi_frontier", 74, true, "", 5, 8, 2, 2, 5, "seek_commissions", 1);
                Geography.Polity(o, "southern_court", "南京明廷", "nanjing", 0, false, "ming", 8, 7, 2, 3, 4, "keep_partners", 2);
                Geography.Polity(o, "joseon", "朝鲜", "joseon", 63, true, "", 18, 5, 2, 3, 3, "keep_partners", 3);
                Geography.Polity(o, "steppe", "草原诸部（合成汇总）", "steppe", 58, true, "", 7, 6, 2, 2, 4, "keep_partners", 1);
                Geography.Office(o, "suzhou", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "songjiang", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "nanjing", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "jianghuai", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "xian", "ming", "ming", new string[]{"ming", "northwest"});
                Geography.Office(o, "shaanxi_frontier", "ming", "northwest", new string[]{"ming", "northwest"});
                Geography.Office(o, "central_plains", "ming", "ming", new string[]{"ming", "northwest"});
                Geography.Office(o, "shuntian", "ming", "ming", new string[]{"later_jin", "ming"});
                Geography.Office(o, "north_china", "ming", "ming", new string[]{"later_jin", "ming"});
                Geography.Office(o, "shanxi", "ming", "ming", new string[]{"ming", "northwest", "steppe"});
                Geography.Office(o, "liaodong", "ming", "ming", new string[]{"later_jin", "ming"});
                Geography.Office(o, "later_jin", "later_jin", "later_jin", new string[]{"later_jin", "ming"});
                Geography.Office(o, "southeast", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "middle_yangtze", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "sichuan", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "southwest", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "lingnan", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "steppe", "steppe", "steppe", new string[]{"steppe"});
                Geography.Office(o, "joseon", "joseon", "joseon", new string[]{"joseon"});
            }
            else if (o.StartYear < 1644)
            {
                Geography.Polity(o, "ming", "明廷", "shuntian", 104, true, "", 12, 8, 3, 3, 3, "hold_districts", 2);
                Geography.Polity(o, "later_jin", "清", "later_jin", 86, true, "", 9, 9, 2, 3, 5, "seek_commissions", 1);
                Geography.Polity(o, "northwest", "西北结社", "shaanxi_frontier", 74, true, "", 5, 8, 2, 2, 5, "seek_commissions", 1);
                Geography.Polity(o, "southern_court", "南京明廷", "nanjing", 0, false, "ming", 8, 7, 2, 3, 4, "keep_partners", 2);
                Geography.Polity(o, "joseon", "朝鲜", "joseon", 63, true, "", 18, 5, 2, 3, 3, "keep_partners", 3);
                Geography.Polity(o, "steppe", "草原诸部（合成汇总）", "steppe", 58, true, "", 7, 6, 2, 2, 4, "keep_partners", 1);
                Geography.Office(o, "suzhou", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "songjiang", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "nanjing", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "jianghuai", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "xian", "ming", "ming", new string[]{"ming", "northwest"});
                Geography.Office(o, "shaanxi_frontier", "ming", "northwest", new string[]{"ming", "northwest"});
                Geography.Office(o, "central_plains", "ming", "ming", new string[]{"ming", "northwest"});
                Geography.Office(o, "shuntian", "ming", "ming", new string[]{"later_jin", "ming"});
                Geography.Office(o, "north_china", "ming", "ming", new string[]{"later_jin", "ming"});
                Geography.Office(o, "shanxi", "ming", "ming", new string[]{"ming", "northwest", "steppe"});
                Geography.Office(o, "liaodong", "ming", "ming", new string[]{"later_jin", "ming"});
                Geography.Office(o, "later_jin", "later_jin", "later_jin", new string[]{"later_jin", "ming"});
                Geography.Office(o, "southeast", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "middle_yangtze", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "sichuan", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "southwest", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "lingnan", "ming", "ming", new string[]{"ming"});
                Geography.Office(o, "steppe", "steppe", "steppe", new string[]{"steppe"});
                Geography.Office(o, "joseon", "joseon", "joseon", new string[]{"joseon"});
            }
            else if (true)
            {
                Geography.Polity(o, "ming", "明廷", "shuntian", 0, false, "", 12, 8, 3, 3, 3, "hold_districts", 2);
                Geography.Polity(o, "later_jin", "清", "shuntian", 86, true, "", 9, 9, 2, 3, 5, "seek_commissions", 1);
                Geography.Polity(o, "northwest", "大顺", "xian", 74, true, "", 5, 8, 2, 2, 5, "seek_commissions", 1);
                Geography.Polity(o, "southern_court", "南京明廷", "nanjing", 65, true, "ming", 8, 7, 2, 3, 4, "keep_partners", 2);
                Geography.Polity(o, "joseon", "朝鲜", "joseon", 63, true, "", 18, 5, 2, 3, 3, "keep_partners", 3);
                Geography.Polity(o, "steppe", "草原诸部（合成汇总）", "steppe", 58, true, "", 7, 6, 2, 2, 4, "keep_partners", 1);
                Geography.Office(o, "suzhou", "ming", "southern_court", new string[]{"ming", "southern_court"});
                Geography.Office(o, "songjiang", "ming", "southern_court", new string[]{"ming", "southern_court"});
                Geography.Office(o, "nanjing", "ming", "southern_court", new string[]{"ming", "southern_court"});
                Geography.Office(o, "jianghuai", "ming", "southern_court", new string[]{"ming", "southern_court"});
                Geography.Office(o, "xian", "ming", "northwest", new string[]{"ming", "northwest"});
                Geography.Office(o, "shaanxi_frontier", "ming", "northwest", new string[]{"ming", "northwest"});
                Geography.Office(o, "central_plains", "ming", "southern_court", new string[]{"ming", "northwest", "southern_court"});
                Geography.Office(o, "shuntian", "ming", "later_jin", new string[]{"later_jin", "ming"});
                Geography.Office(o, "north_china", "ming", "later_jin", new string[]{"later_jin", "ming"});
                Geography.Office(o, "shanxi", "ming", "later_jin", new string[]{"later_jin", "ming", "northwest", "steppe"});
                Geography.Office(o, "liaodong", "ming", "later_jin", new string[]{"later_jin", "ming"});
                Geography.Office(o, "later_jin", "later_jin", "later_jin", new string[]{"later_jin", "ming"});
                Geography.Office(o, "southeast", "ming", "southern_court", new string[]{"ming", "southern_court"});
                Geography.Office(o, "middle_yangtze", "ming", "southern_court", new string[]{"ming", "southern_court"});
                Geography.Office(o, "sichuan", "ming", "southern_court", new string[]{"ming", "southern_court"});
                Geography.Office(o, "southwest", "ming", "southern_court", new string[]{"ming", "southern_court"});
                Geography.Office(o, "lingnan", "ming", "southern_court", new string[]{"ming", "southern_court"});
                Geography.Office(o, "steppe", "steppe", "steppe", new string[]{"steppe"});
                Geography.Office(o, "joseon", "joseon", "joseon", new string[]{"joseon"});
            }
            o.NaturePolicy.Numbers.Add("weather_variation_bp", 500);
            o.NaturePolicy.Numbers.Add("max_hunger_labor_loss_bp", 4000);
            o.NaturePolicy.Numbers.Add("birth_rate_bp", 19);
            o.NaturePolicy.Numbers.Add("base_death_rate_bp", 11);
            o.NaturePolicy.Numbers.Add("hunger_death_rate_bp", 65);
            o.Metadata.Text.Add("source/jianghuai_drought", "eastern China, 1640–41; no simulated magnitude | https://cp.copernicus.org/articles/20/2287/2024/");
            o.Metadata.Text.Add("source/beijing_transition", "Beijing, 1644; dated comparison only | https://www.dpm.org.cn/court/event/159873.html");
            o.Metadata.Text.Add("source/southern_court", "Nanjing, 1644; institutional presence | https://www.dpm.org.cn/court/event/159031.html");
            o.Metadata.Text.Add("source/northwest", "northwestern coalition and Dashun; no fiscal quantities | https://www.dpm.org.cn/research_talk/252316.html");
            o.Metadata.Text.Add("source/crop_water", "local farm practice; does not calibrate catchments | https://upload.wikimedia.org/wikipedia/commons/7/7f/NLC511-023031404036407-36514_%E8%BE%B2%E8%AA%AA.pdf#page=26");
            o.Metadata.Text.Add("source/remittance", "a specific official transport case, 1629; no network capacities | https://www.shidianguji.com/book/CADAL02082992/chapter/1lanufgv65fl5");
        }
    }
}
