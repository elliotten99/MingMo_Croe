using System;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string Bench = "trade/craft/bench/";
        private const int RustAfter = 6 * CraftRules.Period;

        // Two resident seats can take turns at the one finishing operation.
        // Their names and preferences give neither an extra hand nor expertise.
        private bool PersonalFinish => atlas != null &&
            (!options.Parameters.TryGetValue("v5/autonomy", out var mode) || mode.N("enabled", 1) == 1);

        private static string Weaver(string id, int slot) => Member + Key(id, "weaver", Number(slot));

        private void PlanApprentice(int day, DomainState plan)
        {
            if (!PersonalFinish) return;
            foreach (var region in opening.Regions.Values)
            {
                string id = region.Id;
                var row = plan.Rows["local/" + id];
                string key = Bench + id;
                if ((day - 1) % CraftRules.Period == 0)
                {
                    var shop = state.Domains["nonfarm"].Rows[id];
                    if (region.N("textile_frames") == 0 || shop.N("v5/yarn/cotton") == 0) continue;
                    ChooseFinish(day, plan, id, key, shop);
                }
                if (!plan.Rows.TryGetValue(key,out var job) || job.N("opened") != day-(day-1)%CraftRules.Period)
                    continue;
                if (job.S("solo") == "" || plan.Rows[job.S("solo")].N("index") > row.N("opened_people"))
                    row.Numbers["craft_declined"] = 1;
                else if (job.S("pupil") != "" && row.N("opened_people") >= 2)
                    row.Numbers["craft_pair"] = 1;
            }
        }

        private void ChooseFinish(int day, DomainState plan, string id, string key, Record shop)
        {
            var old = state.Domains[DayFrame].Rows["local/" + id];
            plan.Rows.Remove(key+"/guide");
            plan.Rows.Remove(key+"/learn");
            plan.Rows.Remove(key+"/solo/2");
            plan.Rows.Remove(key+"/solo/1");
            var bench = plan.Rows[key] = new Record();
            bench.Numbers["opened"] = day;
            bench.Numbers["known_day"] = day - 1;
            bench.Numbers["yarn"] = shop.N("v5/yarn/cotton");
            var people = new Record[2];
            var ballots = new Record[2];
            for (int i = 0; i < Math.Min(2, old.N("closed_people")); i++)
            {
                var person = people[i] = Participant(plan, id, "weaver", i+1, day);
                var actor = Outlook(person, old, day, 8);
                // A full run of handwork makes household work more attractive.
                // The burden falls away during a break. A guided worker still
                // needs an independent success before offering instruction.
                long relief = 1 + (old.N("window_gap") > 0 ? 1 : 0) +
                    (person.N("finish_active") == day-1 ? person.N("finish_run") * 2 : 0);
                long value = 5 + Math.Min(2, shop.N("cloth_unmet")) + person.N("finish_skill");
                var retain = OptionFor("home","retain",id,id,relief,0,duty:1);
                var finish = OptionFor("finish",CraftRules.Method,id,"workshop/"+id,value,1,1,8);
                var vote = ballots[i] = LocalChoice.Select(actor,day,id,"finish_cloth",new[] { retain, finish });
                vote.Numbers["home_value"] = relief;
                vote.Numbers["skill"] = person.N("finish_skill");
                plan.Rows[key+"/solo/"+Number(i+1)] = vote;
            }
            int lead = -1;
            for (int i=0; i<2; i++)
                if (ballots[i]?.S("choice") == "finish" && (lead < 0 ||
                    ballots[i].N("score") > ballots[lead].N("score") ||
                    ballots[i].N("score") == ballots[lead].N("score") &&
                    people[i].N("finish_solo") < people[lead].N("finish_solo"))) lead = i;
            if (lead < 0) return;
            var main = people[lead];
            bench.Text["solo"] = main.S("seat");
            // The previous shift establishes a chance to try. A new hand
            // cannot inherit a different finisher's technique at the bench.
            bool novice = main.N("finish_active") == 0 && plan.Rows[CraftSite+id].N("last_success") > 0;
            bench.Numbers["rusty"] = novice ? 1 : main.N("finish_rusty");
            var pupil = people[1-lead];
            if (pupil == null || pupil.N("finish_skill") != 0 || main.N("finish_skill") == 0 ||
                main.S("finish_solo_lot") == "" || main.N("finish_solo_day") <= main.N("finish_lapsed")) return;
            Record Consider(Record person, string role, Record other, long benefit)
            {
                var actor = Outlook(person,old,day,8);
                var work = OptionFor(role,role,other.S("id"),"workshop/"+id,benefit,1,role=="guide" ? 2 : 1,8);
                var keep = OptionFor("retain","retain",id,id,2 + Math.Min(2,old.N("window_gap")),0,duty:1);
                var choice = LocalChoice.Select(actor,day,id,"share_method",new[] { keep, work });
                choice.Text["basis_lot"] = main.S("finish_solo_lot");
                choice.Text["basis_batch"] = main.S("finish_solo_batch");
                plan.Rows[key+"/"+role] = choice;
                return choice;
            }
            var teach = Consider(main,"guide",pupil,6 + Math.Min(1,main.N("taught")));
            var learn = Consider(pupil,"learn",main,6 + Math.Min(2,shop.N("cloth_unmet")));
            if (teach.S("choice") != "guide" || learn.S("choice") != "learn") return;
            bench.Text["pupil"] = pupil.S("seat");
            bench.Text["source"] = main.S("finish_solo_lot");
            bench.Text["source_batch"] = main.S("finish_solo_batch");
        }

        private static void ProjectApprentice(int day, DomainState plan, string id, Record shop)
        {
            if (!plan.Rows.TryGetValue(Bench+id,out var job) || job.N("opened") != day-CraftRules.Period+1) return;
            shop.Numbers["craft_pair"] = job.S("pupil") != "" ? 1 : 0;
            shop.Numbers["craft_rusty"] = job.N("rusty");
        }

        private void CloseApprentice(int day, DomainState frame, string id, Record local, Batch batch)
        {
            if (!PersonalFinish) return;
            var rows = frame.Rows;
            var window = rows["local/"+id];
            long tried = local.N("v5/finishing_labor"), guided = local.N("v5/guidance_labor");
            bool made = local.N("v5/woven/fine")+local.N("v5/woven/named") > 0;
            var work = batch.Industry[id];
            if (guided < 0 || guided > tried || guided > window.N("prod_ready/guide") ||
                guided + tried + work.SectorWorkers + new IndustryCapacity().RequiredLabor(work) > work.WorkersUsed)
                throw new InvalidOperationException("Unworked finishing time at " + id);
            if (tried > 0)
            {
                var job = rows[Bench+id];
                var tutor = rows[job.S("solo")];
                var worker = guided == 1 ? rows[job.S("pupil")] : tutor;
                if (job.N("opened") != day-CraftRules.Period+1 || guided == 1 && (worker == tutor ||
                    rows[Bench+id+"/guide"].S("choice") != "guide" || rows[Bench+id+"/learn"].S("choice") != "learn" ||
                    tutor.N("finish_skill") != 1 || tutor.S("finish_solo_lot") != job.S("source") ||
                    tutor.S("finish_solo_batch") != job.S("source_batch") || tutor.N("finish_solo_day") >= job.N("opened")))
                    throw new InvalidOperationException("Unbacked finishing lesson at " + id);
                void Attend(Record person, string role)
                {
                    long seconds = CraftRules.Period * (long)ProductiveSeconds(SecondsPerDay);
                    Add(person,role+"_seconds",seconds);
                    person.Numbers["finish_run"] = person.N("finish_active") == day-CraftRules.Period ?
                        person.N("finish_run")+1 : 1;
                    person.Numbers["finish_active"] = day;
                    person.Text["finish_batch"] = batch.Id;
                    person.Text["finish_role"] = role;
                }
                Attend(worker,"finish");
                job.Text["worked"] = worker.S("id");
                job.Text["batch"] = batch.Id;
                if (guided == 1)
                {
                    Attend(tutor,"guide");
                    job.Text["guided_by"] = tutor.S("id");
                    worker.Text["last_teacher"] = tutor.S("id");
                    worker.Text["lesson_source"] = job.S("source");
                    worker.Text["lesson_batch"] = batch.Id;
                    Add(worker,"lessons",1);
                    Add(tutor,"taught",1);
                }
                worker.Numbers["finish_rusty"] = 0;
                if (made)
                {
                    string lot = rows[CraftSite+id].S("last_lot");
                    job.Text["made"] = lot;
                    worker.Text["finish_lot"] = lot;
                    worker.Numbers["finish_skill"] = 1;
                    if (guided == 0)
                    {
                        worker.Text["finish_solo_lot"] = lot;
                        worker.Text["finish_solo_batch"] = batch.Id;
                        worker.Numbers["finish_solo_day"] = day;
                        Add(worker,"finish_solo",1);
                    }
                }
                else Add(worker,"finish_failed",1);
            }
            // Decay is measured from this person's last worked batch, including
            // guidance. Neither an old sale nor a busy neighbour refreshes it.
            for (int i=1;i<=2;i++)
                if (rows.TryGetValue(Weaver(id,i),out var person) && person.N("finish_skill") == 1 &&
                    day-person.N("finish_active") >= RustAfter)
                {
                    person.Numbers["finish_skill"] = 0;
                    person.Numbers["finish_rusty"] = 1;
                    person.Numbers["finish_lapsed"] = day;
                }
        }
    }
}
