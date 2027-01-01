using System.Collections.Generic;
using System.Linq;

namespace MingMo.People.Agency.Living
{
    public sealed partial class Resident
    {
        // Use the same personal evidence as a direct attempt. Listing a
        // technique makes no claim about its physical success or permission.
        public IReadOnlyList<Operation> ManualOptions() =>
            methods.Repeatable.Select(op => ManualAction(op.Id)?.Step)
                .Where(step => step != null).OrderBy(step => step.Id).ToList().AsReadOnly();
    }

    public sealed partial class Listener
    {
        // Each record and its parts are immutable. Hearing another phrase
        // replaces the entry in memory without changing an earlier view.
        public IReadOnlyList<HearingRecord> HeardLines() =>
            memory.Values.OrderBy(line => line.Id).ToList().AsReadOnly();
    }
}
