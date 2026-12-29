namespace MingMo.WorldFrame;

// Responsibility index of docs/v6/DOMAINS.md. Mappings name evidence to read,
// not completion or causal claims. Some entries are only aggregate proxies.
internal static class AtlasContract
{
    internal sealed record Domain(string Id, string Scope, string[] Products, string Limit);
    internal static readonly Domain[] Domains = {
        new("D01","space/time", ["clock","batch"],"reference locations and model seconds"),
        new("D02","weather", ["land"],"warning and optional losses, not calibrated weather"),
        new("D03","land/water", ["land","continuity"],"stocks and lagged moisture, not verified ecology"),
        new("D04","population", ["households"],"regional census, no individual attribution"),
        new("D05","nutrition", ["households","continuity"],"prior exposure, not an individual diagnosis"),
        new("D06","migration", ["households","exchange"],"arrivals and exits, not a settlement history"),
        new("D07","primary sectors", ["land","work","batch"],"available stock differs from harvest"),
        new("D08","industry", ["work","batch"],"work time and aggregate industry, not every project"),
        new("D09","education", ["community"],"attendance does not prove learning"),
        new("D10","labor", ["work","continuity"],"capacity and actual time differ"),
        new("D11","culture", ["community"],"kin and mutual aid proxies only"),
        new("D12","markets", ["batch","exchange","lineage"],"posting differs from settlement"),
        new("D13","credit", ["exchange","lineage"],"claims, not proof of reinvestment"),
        new("D14","transport", ["exchange","work"],"flow pool and receipts, not precise positions"),
        new("D15","institutions", ["community","authority","batch"],"attendance and jurisdiction, incomplete justice"),
        new("D16","public finance", ["authority","batch","exchange"],"policy differs from collection"),
        new("D17","security", ["batch","authority"],"funded services only, not combat"),
        new("D18","politics/diplomacy", ["authority","batch","exchange"],"jurisdiction and possible compact stages"),
        new("D19","information", ["exchange","lineage"],"research archive, not actor knowledge"),
        new("D20","history", ["batch","clock"],"evidence and history facts, no generational proof")
    };
}
