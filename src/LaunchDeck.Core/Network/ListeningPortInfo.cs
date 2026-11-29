namespace LaunchDeck.Core.Network;

public sealed record ListeningPortInfo(
    int Port,
    string LocalAddress,
    string AddressFamilies,
    int Pid,
    string ProcessName,
    string? ExecutablePath,
    string? MatchedWorkLabel,
    bool IsSystemProcess,
    bool IsProtected,
    string? ProtectedReason);
