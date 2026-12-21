using DitaStudio.Core.Model;

namespace DitaStudio.Core.Editing;

/// <summary>Место между блоками: вставить в Parent на ElementIndex перед/после Anchor.</summary>
public sealed record InsertPoint(DitaNode Anchor, DitaNode Parent, int Index, bool Before = false);
