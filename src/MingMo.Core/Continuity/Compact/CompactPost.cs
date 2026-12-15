using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private void OpenCompact(DomainState frame,Observation offer)
        {
            if (offer.Topic!=OfferLetter || !DailyCompacts) return;
            string actor = offer.Source.Substring(7), peer = offer.Recipient.Substring(7);
            var v = offer.Values;
            string proposal = v.S("proposal");
            long until = checked(30*v.N("until"));
            if (proposal!=actor+"/"+peer+"/"+Number(offer.SourceMonth) || v.Refs.Count!=1 ||
                !state.SignalPools.TryGetValue(v.Refs[0],out var returnNote) || returnNote.Recipient!=offer.Source ||
                returnNote.Topic!="regional_return" || !CompactReadable(returnNote,checked(offer.SourceMonth*30)))
                throw new InvalidOperationException("Cabinet proposal lacks its local basis");
            v.Numbers["post_expires_day"] = until;
            var row = frame.Row(Compact+proposal);
            row.Text["proposal"] = proposal;
            row.Text["issuer"] = actor;
            row.Text["partner"] = peer;
            row.Text["offer"] = offer.Id;
            row.Numbers["offer_day"] = v.N("post_sent_day");
            row.Numbers["until"] = until;
            row.Text["stage"] = "offer";
            row.Refs.Add(offer.Id);
            if (LocalSeat(state,actor,out var seat))
            {
                StampSeat(row,"issuer",seat);
                v.Text["issuing_seat"]=seat.Region;
            }
            else row.Text["stage"] = "authority_lapsed";
        }

        // Use the ordinary signal archive and postal route planner. As with
        // daily freight, the period batch takes over the provisional identity.
        private void SendCompactPost(int day,DomainState frame,Record row,Observation prior,string key,string topic)
        {
            int month = BusinessMonthForDay(day);
            var session = new Batch { Month=month, Id=FreightBatch(month), CutoffExclusive=day };
            string proposal = row.S("proposal");
            var letter = new Signal { Sender=prior.Recipient, Recipient=prior.Source, Topic=topic };
            var v = letter.Values;
            v.Text["proposal"] = v.Text["observation_key"] = proposal;
            v.Text["decision"] = row.S("decision");
            v.Text["issuing_seat"] = row.S("office");
            v.Numbers["until"] = v.Numbers["valid_until"] = prior.Values.N("until");
            v.Refs.Add(prior.Id);
            AddSignal(state,session,letter,false);
            string id = Key("stat",Number(month),letter.Sender,letter.Recipient,topic,proposal);
            var note = state.SignalPools[id];
            note.Values.Numbers["post_window_start"] = day;
            QueuePostLetter(note,day,frame,PostRoads(day),"compact/"+Number(day));
            row.Text[key] = id;
            row.Numbers[key+"_day"] = day;
            row.Text["stage"] = key;
            row.Refs.Add(id);
        }

        private void CloseCompactDay(int day,WorldState before,DomainState frame)
        {
            if (!DailyCompacts) return;
            DomainState polity = null;
            foreach (var p in WithPrefix(frame,Compact).ToArray())
            {
                var row = p.Value;
                foreach (string key in new[]{"offer","reply","confirmation"})
                    if (row.S(key).Length>0 && row.N(key+"_received")==0 &&
                        state.SignalPools[row.S(key)].Status=="received")
                        row.Numbers[key+"_received"] = state.SignalPools[row.S(key)].Values.N("post_received_day");
                // Check each seal against its own local administration at
                // turnover. This never tells the other party of the change.
                if (day%30==0)
                    foreach (string side in new[]{"issuer","partner"})
                        if (row.S(side+"_seat").Length>0 && row.N(side+"_suspended_day")==0 &&
                            !CurrentSeat(state,row,side)) row.Numbers[side+"_suspended_day"]=day;
                if (row.N("office_day")!=day) continue;
                if (polity==null)
                {
                    if (ReferenceEquals(state.SignalPools,before.SignalPools))
                        state.SignalPools=Table(state.SignalPools);
                    polity=state.Domains["polities"]=new DomainState { Rows=Table(state.Domains["polities"].Rows) };
                }
                string action = row.S("action");
                var note = before.SignalPools[row.S(action)];
                string actor = row.S("actor"), other = note.Source.Substring(7);
                string relationKey = "relation/"+actor+"/"+other;
                var terms = polity.Rows[relationKey] = polity.Rows.TryGetValue(relationKey,out var prior) ?
                    EnvironmentRules.CloneRecord(prior) : new Record();
                bool assent = row.S("decision")=="agree";
                if (action=="offer")
                {
                    terms.Numbers["answered_month"] = note.SourceMonth;
                    SendCompactPost(day,frame,row,note,"reply",ReplyLetter);
                }
                else if (action=="reply")
                {
                    terms.Text["read_reply"] = note.Id;
                    terms.Text["decision"] = row.S("decision");
                    if (assent) SendCompactPost(day,frame,row,note,"confirmation",ConfirmLetter);
                    else row.Text["stage"]="declined";
                }
                else row.Text["stage"]="active";
                if (assent && action!="offer")
                {
                    string side = action=="reply" ? "issuer" : "partner";
                    row.Numbers[side+"_recognized"] = day;
                    terms.Numbers["truce_until"] = Math.Max(terms.N("truce_until"),note.Values.N("until"));
                    terms.Text["civil_receipt"] = note.Id;
                    terms.Numbers["civil_read_day"] = day;
                }
            }
            if (day%30!=0) return;
            var facts = new List<Fact>();
            foreach (var p in WithPrefix(frame,Compact))
                foreach (string stage in new[]{"offer","reply","confirmation"})
                {
                    var r=p.Value;
                    long read = r.N(stage+"_read_day");
                    if (read<=day-30 || read>day) continue;
                    var f = new Fact { Topic="civil_compact_review", Basis=r.S(stage),
                        Subject=stage=="reply"?r.S("issuer"):r.S("partner") };
                    f.Numbers["read_day"] = read;
                    f.Numbers["until"] = r.N("until");
                    f.Text["proposal"] = r.S("proposal");
                    f.Text["stage"] = stage;
                    f.Text["decision"] = r.S("decision");
                    if (stage=="offer") { f.Refs.Add(r.S("report")); f.Refs.Add(r.S("statement")); }
                    facts.Add(f);
                }
            state.Batches[state.Month].Facts.Add("civil_compact",facts);
        }

        private void ValidateCompact(DomainState frame)
        {
            foreach (var p in WithPrefix(frame,Compact))
            {
                var row=p.Value;
                string source="polity:"+row.S("issuer"), recipient="polity:"+row.S("partner");
                string previous="";
                bool agree=row.S("decision")=="agree";
                if (p.Key!=Compact+row.S("proposal") || row.S("offer")=="" ||
                    row.N("issuer_recognized")!=(agree ? row.N("reply_read_day") : 0) ||
                    row.N("partner_recognized")!=(agree ? row.N("confirmation_read_day") : 0) ||
                    row.N("offer_read_day")!=row.N("reply_day") ||
                    row.N("issuer_recognized")!=row.N("confirmation_day"))
                    throw new InvalidDataException("Unverified civil consent");
                foreach (string stage in new[]{"offer","reply","confirmation"})
                {
                    string id=row.S(stage);
                    long read=row.N(stage+"_read_day");
                    if (id.Length==0)
                    {
                        if (read!=0 || row.N(stage+"_day")!=0 || row.N(stage+"_received")!=0)
                            throw new InvalidDataException("Civil receipt without mail");
                        continue;
                    }
                    string topic=stage=="offer"?OfferLetter:stage=="reply"?ReplyLetter:ConfirmLetter;
                    if (!state.SignalPools.TryGetValue(id,out var n) || n.Source!=source || n.Recipient!=recipient ||
                        n.Topic!=topic || n.Values.N("post_expires_day")!=row.N("until") ||
                        n.Status!="undeliverable" && n.Values.N("post_sent_day")!=row.N(stage+"_day") ||
                        stage!="offer" && n.Values.S("decision")!=row.S("decision") ||
                        n.Values.S("proposal")!=row.S("proposal") || n.Values.N("until")*30!=row.N("until") ||
                        n.Values.N("post_received_day")!=row.N(stage+"_received") ||
                        previous.Length!=0 && (n.Values.Refs.Count!=1 || n.Values.Refs[0]!=previous) ||
                        read>0 && (!CompactReadable(n,checked((int)read)) || read>state.Day || read%30==0 ||
                            row.N(stage+"_signed_at")!=CloseAt(read-1)+WorkClose))
                        throw new InvalidDataException("Invalid civil correspondence");
                    previous=id;
                    (source,recipient)=(recipient,source);
                }
            }
        }
    }
}
