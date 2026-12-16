using System;

namespace MingMo.Core.Continuity
{
    // LevyOffice.Staff has already deducted the civic docket, market,
    // known arrivals and canal work. Never manufacture another seat merely
    // because the same worker also holds a specialist qualification.
    public static class OfficeShift
    {
        public static long Remaining(Record desk) =>
            desk.N("day")%30==0 ? 0 : DocketRoom(desk);

        internal static long DocketRoom(Record desk) =>
            Math.Max(0, desk.N("free")-desk.N("review_today")-
                desk.N("service_today")-desk.N("extra_today"));

        public static bool Reserve(Record desk,string purpose,bool clerical=false)
        {
            if(purpose!="selection" && purpose!="compact" && purpose!="introduction" && purpose!="justice" && purpose!="faculty")throw new ArgumentException("Unknown office docket");
            long left=Remaining(desk);
            if(desk.N("day")%30==0 && (purpose=="selection" || purpose=="justice") &&
                desk.N("docket_shifts")>desk.N("service_today")+desk.N("extra_today"))
                left=DocketRoom(desk);
            if(left==0)return false;
            long available=Math.Max(0,desk.N("available_clerical")-desk.N("clerical_today")-
                desk.N("extra_clerical_today"));
            if(clerical && available==0)return false;
            // Fill ordinary shifts first. Record specialty use even when an
            // ordinary task occupies the last available clerical worker.
            bool specialty=clerical || available>=left;
            void Book(string name) => desk.Numbers[name]=checked(desk.N(name)+1);
            Book("extra_today");
            Book(purpose+"_today");
            if(specialty)
            {
                Book("extra_clerical_today");
                Book(purpose+"_clerical_today");
            }
            return true;
        }

        internal static bool Covered(Record desk)
        {
            long total=desk.N("extra_today"), clerks=desk.N("extra_clerical_today");
            if(desk.N("day")%30==0 && (desk.N("review_today")!=0 ||
                total!=desk.N("selection_today")+desk.N("justice_today") ||
                desk.N("docket_shifts")!=total+desk.N("service_today")))return false;
            if(total<0 || clerks<0 || clerks>total ||
                total+desk.N("review_today")+desk.N("service_today")>desk.N("free") ||
                clerks+desk.N("clerical_today")>desk.N("available_clerical"))return false;
            foreach(var purpose in new[]{"selection","compact","introduction","justice","faculty"})
            {
                long n=desk.N(purpose+"_today"), c=desk.N(purpose+"_clerical_today");
                if(n<0 || c<0 || c>n)return false;
                total-=n;clerks-=c;
            }
            return total==0 && clerks==0;
        }
    }
}
