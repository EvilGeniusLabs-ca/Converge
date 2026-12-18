namespace Converge.Sessions
{
    // A session whose remote picture is measured (StreamStats), for the connection
    // information window (Decisions.md: Connection information window). SSH has no
    // picture to measure.
    public interface IMeasuredStream
    {
        StreamStats Stats { get; }

        // What a reading was taken under - desktop size, colour depth, and so on - as
        // label and value, in the order shown
        IReadOnlyList<KeyValuePair<string, string>> StreamFacts();
    }
}
