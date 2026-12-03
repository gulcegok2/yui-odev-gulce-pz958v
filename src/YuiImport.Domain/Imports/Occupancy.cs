namespace YuiImport.Domain.Imports;

public sealed class Occupancy
{
    public Occupancy(
        IReadOnlyDictionary<string, KeyOccupant> nationalIds,
        IReadOnlyDictionary<string, KeyOccupant> customerIds)
    {
        NationalIds = nationalIds;
        CustomerIds = customerIds;
    }

    public static Occupancy Empty { get; } = new(
        new Dictionary<string, KeyOccupant>(StringComparer.Ordinal),
        new Dictionary<string, KeyOccupant>(StringComparer.Ordinal));

    public IReadOnlyDictionary<string, KeyOccupant> NationalIds { get; }
    public IReadOnlyDictionary<string, KeyOccupant> CustomerIds { get; }
}
