namespace UrlShortener.Storage;

public enum AddOutcome
{
    Created,   // the code was new and the row was written
    Existing,  // dedupe is on and the long URL already had a code; Code holds that code
    CodeTaken  // the code is already used by another URL
}

public readonly record struct AddResult(AddOutcome Outcome, string Code);

public interface IUrlStore
{
    int Count { get; }
    bool TryGetCode(string longUrl, out string code);
    bool TryGetLongUrl(string code, out string longUrl);

    // Atomic: the check and the write happen as one step.
    // In a database: a primary key on code and a unique index on the long URL hash.
    AddResult Add(string code, string longUrl, bool dedupe);
}
