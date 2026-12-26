using GtpsGuard.Net;

namespace GtpsGuard.Filtering;

public readonly record struct FlowKey(ClientAddress Address, ushort PlayerPort, ushort GamePort);
