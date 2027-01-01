using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string GeographySourceCore =
            "ab51d5778072f12eee48df57335d8201c82f50b41b2a2df73abb2d6af5b87a9c";

        // Compute the historic manifest for comparison only. Never give an
        // executable rule another build's ImplementationId. The original
        // opening includes its labels, directions and transport schedule.
        private string GeographySourceConfiguration(Opening original)
        {
            var versions=new SortedDictionary<string,string>(StringComparer.Ordinal);
            void Register(string id,string version,bool publishes=false)
            {
                if(!rules.TryGetValue(id,out var rule) || rule.Version!=version ||
                    rule.ImplementationId!=SourceIdentity.Sha256 || rule.PublishesPopulationReceipts!=publishes)
                    throw new InvalidDataException("Geography upgrade requires the seven compatible formal rules.");
                versions.Add(id,publishes ? WorldSave.Digest(version,GeographySourceCore,"population-receipts")
                                         : WorldSave.Digest(version,GeographySourceCore));
            }
            Register("land","tenure/1");
            Register("nonfarm","textiles/2");
            Register("environment","environment/1",true);
            Register("history","history/1");
            Register("polities","polities/2");
            Register("economy","economy/1");
            Register("public","public/1");
            if(versions.Count!=rules.Count)throw new InvalidDataException("Additional world rules.");
            var scenario=WorldSave.Copy(options);
            scenario.Parameters.Remove(DailyPhaseCheckpointOption);
            var prior=WorldSave.Copy(original);
            // f4b80e8 used the Qing label from the 1636 opening. Rebuild
            // that exact input only for the historic manifest comparison.
            if(prior.StartYear==1636)prior.Polities["later_jin"].Label="清";
            if(QualificationTransportEnabled)prior.Metadata.Numbers["qualification_transport_enabled"]=1;
            else prior.Metadata.Numbers.Remove("qualification_transport_enabled");
            return WorldSave.Digest(EngineVersion,prior,scenario,versions);
        }

        internal World UpgradeGeography(WorldSave.Header header,Opening original,out Record receipt)
        {
            string source=GeographySourceConfiguration(original);
            if(header.DayCheckpoint.Completed.Interventions.Exists(i=>i is DistrictReviewChange) ||
               header.DayCheckpoint.Completed.Batches.Values.Any(b=>b.Facts.ContainsKey("districts")))
                throw new InvalidDataException("Unexpected prior district history.");
            if(source!=header.Configuration || source==configHash ||
               WorldSave.Digest(header.Options)!=WorldSave.Digest(options))
                throw new InvalidDataException("Unsupported geography source or changed opening. Keep the original save and use its exact build (f4b80e8 for this import).");

            // Reconstruct every original second, including pending wages,
            // ration, travel and charter reservations, before changing a token.
            RestoreClockDay(header.DayCheckpoint,header.ArrivalStatusChoices,source);
            if(StateDigest(source,dayProgress)!=header.Result)
                throw new InvalidDataException("Source geography checkpoint disagrees with its recorded state.");

            string previous=OpenDayPhase==0 ? DayStamp(source) : dayProgress.LastP1.ResultToken;
            if(OpenDayPhase!=0)
            {
                int second=secondInDay,day=OpenDayPhase;
                var oldFirst=dayProgress.LastP1;
                state=LatestClose;
                ClearClock();
                reservedDay=null;
                reservedRoadRoom=null;
                // P2 is closed history. Only this open reservation can acquire
                // a new base and a new token to authorize its future completion.
                dayProgress=new DayProgress { LastP2=dayProgress.LastP2 };
                CommitDayPhase(day,"P1",DayPhaseToken());
                if(second!=0)RunUntil(second);
                var comparison=new DayProgress { LastP1=oldFirst,LastP2=dayProgress.LastP2,
                    PendingRations=dayProgress.PendingRations };
                if(StateDigest(source,comparison)!=header.Result)
                    throw new InvalidDataException("Upgrading the open phase changed its committed prefix.");
            }

            // Re-open via the ordinary current-build reader. Nothing in the
            // import changes the normal Load configuration or digest checks.
            var verified=Game.Restore(Save());
            if(verified.StateHash()!=StateHash() || verified.ElapsedSeconds!=ElapsedSeconds)
                throw new InvalidDataException("Upgraded geography checkpoint did not round-trip.");
            receipt=new Record();
            receipt.Text["source_core"]=GeographySourceCore;
            receipt.Text["source_configuration"]=source;
            receipt.Text["source_state"]=header.Result;
            receipt.Text["source_token"]=previous;
            receipt.Text["target_core"]=SourceIdentity.Sha256;
            receipt.Text["target_configuration"]=configHash;
            receipt.Text["target_state"]=verified.StateHash();
            receipt.Text["target_token"]=verified.DayPhaseToken();
            receipt.Numbers["source_seconds"]=ElapsedSeconds;
            receipt.Numbers["closed_day"]=Day;
            receipt.Numbers["open_day"]=OpenDayPhase;
            return verified;
        }
    }
}
