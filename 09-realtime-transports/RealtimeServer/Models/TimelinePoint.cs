namespace RealtimeServer.Models;

// Connection attempts and admissions in one 100 ms slice, measured from the last ResetStats call.
public sealed record TimelinePoint(int Ms, int Attempts, int Admitted);
