using System;

namespace MingMo.Core
{
    // The economic district alone places or releases residents. Its local return
    // can inform a later public shift; the completed shift issues finite places.
    internal sealed class LocalShelter
    {
        internal Observation Report;
        internal long Waiting,Ready;

        internal static LocalShelter Read(MonthInput i,string rid,Record recovery,Observation market)
        {
            if(!i.Options.Parameters.TryGetValue("outcome_feedback",out var mode) || mode.N("enabled")!=1 ||
                !LocalInstitutions.Enabled(i,"shelter_feedback_enabled") || market==null ||
                market.Recipient!="region:"+rid || market.Source!=market.Recipient ||
                market.Status!="received" || market.ReceivedMonth>=i.Month || market.SourceMonth<=0 ||
                market.ReceivedMonth<=market.SourceMonth || i.Month-market.SourceMonth>4)return null;
            var v=market.Values;
            if(v.S("region")!=rid || v.S("controller")!=i.Jurisdictions[rid].Controller ||
                v.N("as_of")!=market.SourceMonth || !v.Numbers.ContainsKey("unsheltered") ||
                !v.Numbers.ContainsKey("kin_hosted") || !v.Numbers.ContainsKey("service_hosted"))return null;
            long displaced=v.N("displaced"),unhoused=v.N("unsheltered"),kin=v.N("kin_hosted"),hosted=v.N("service_hosted");
            if(unhoused<0 || kin<0 || hosted<0 || displaced<unhoused || kin>displaced-unhoused ||
                hosted!=displaced-unhoused-kin || displaced>v.N("people"))return null;
            // Wait for a local accounting period after the last permit's term.
            // The same waiting cohort cannot repeatedly issue itself fresh places.
            return new LocalShelter{Report=market,Waiting=unhoused,
                Ready=market.SourceMonth>recovery.N("resident_permit_until")?unhoused:0};
        }

        internal void Describe(Record values)
        {
            var v=Report.Values;
            values.Text["housing_report"]=Report.Id;values.Numbers["housing_source_month"]=Report.SourceMonth;
            values.Numbers["housing_received_month"]=Report.ReceivedMonth;
            values.Numbers["housing_displaced"]=v.N("displaced");values.Numbers["reported_unsheltered"]=Waiting;
            values.Numbers["reported_kin_hosted"]=v.N("kin_hosted");values.Numbers["reported_service_hosted"]=v.N("service_hosted");
            values.Numbers["reported_service_admitted"]=v.N("service_admitted");
            values.Numbers["reported_service_continued"]=v.N("service_continued");values.Numbers["reported_service_released"]=v.N("service_released");
            string receipt=v.S("service_receipt");
            if(receipt.Length>0 && v.Refs.Contains(receipt))
            {values.Text["reported_service_receipt"]=receipt;values.Refs.Add(receipt);}
            if(!values.Refs.Contains(Report.Id))values.Refs.Add(Report.Id);
        }
    }
}
