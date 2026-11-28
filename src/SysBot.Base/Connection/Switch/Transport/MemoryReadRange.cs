namespace SysBot.Base;

/// <summary>A positive-length memory read. Offsets are relative to the specified base.</summary>
public readonly record struct MemoryReadRange(ulong Offset,int Length);
