namespace EContractHub.Models.ViewModels;

public enum DiffStatus
{
    Unchanged,
    Added,
    Modified,
    Removed
}

public class FieldDiffItem
{
    public string Section { get; set; } = string.Empty;
    public string FieldName { get; set; } = string.Empty;
    public string FieldLabel { get; set; } = string.Empty;
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public DiffStatus Status { get; set; } = DiffStatus.Unchanged;
}

public class ClauseDiffItem
{
    public string ClauseId { get; set; } = string.Empty;
    public int? OldOrder { get; set; }
    public int? NewOrder { get; set; }
    public string? OldTitle { get; set; }
    public string? NewTitle { get; set; }
    public string? OldContent { get; set; }
    public string? NewContent { get; set; }
    public DiffStatus Status { get; set; } = DiffStatus.Unchanged;
}

public class ContractDiffResult
{
    public string ContractId { get; set; } = string.Empty;
    public int OldVersion { get; set; }
    public int NewVersion { get; set; }
    public string OldFilePath { get; set; } = string.Empty;
    public string NewFilePath { get; set; } = string.Empty;

    public List<FieldDiffItem> MetadataDiffs { get; set; } = new();
    public List<FieldDiffItem> SideADiffs { get; set; } = new();
    public List<FieldDiffItem> SideBDiffs { get; set; } = new();
    public List<ClauseDiffItem> ClauseDiffs { get; set; } = new();

    public int AddedCount =>
        MetadataDiffs.Count(x => x.Status == DiffStatus.Added)
        + SideADiffs.Count(x => x.Status == DiffStatus.Added)
        + SideBDiffs.Count(x => x.Status == DiffStatus.Added)
        + ClauseDiffs.Count(x => x.Status == DiffStatus.Added);

    public int ModifiedCount =>
        MetadataDiffs.Count(x => x.Status == DiffStatus.Modified)
        + SideADiffs.Count(x => x.Status == DiffStatus.Modified)
        + SideBDiffs.Count(x => x.Status == DiffStatus.Modified)
        + ClauseDiffs.Count(x => x.Status == DiffStatus.Modified);

    public int RemovedCount =>
        MetadataDiffs.Count(x => x.Status == DiffStatus.Removed)
        + SideADiffs.Count(x => x.Status == DiffStatus.Removed)
        + SideBDiffs.Count(x => x.Status == DiffStatus.Removed)
        + ClauseDiffs.Count(x => x.Status == DiffStatus.Removed);

    public int UnchangedCount =>
        MetadataDiffs.Count(x => x.Status == DiffStatus.Unchanged)
        + SideADiffs.Count(x => x.Status == DiffStatus.Unchanged)
        + SideBDiffs.Count(x => x.Status == DiffStatus.Unchanged)
        + ClauseDiffs.Count(x => x.Status == DiffStatus.Unchanged);

    public bool HasChanges => AddedCount > 0 || ModifiedCount > 0 || RemovedCount > 0;
}
