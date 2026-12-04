namespace YuiImport.Application.Common;

public sealed class ImportOptions
{
    public const string SectionName = "Import";

    public int BatchSize { get; set; } = 5000;
    public int MaxConcurrentJobs { get; set; } = 2;
    public int LeaseSeconds { get; set; } = 120;
    public int HeartbeatSeconds { get; set; } = 30;
    public int BatchRetryCount { get; set; } = 3;
    public int MaxJobAttempts { get; set; } = 3;
    public int RetryCooldownSeconds { get; set; } = 60;
    public long MaxUploadBytes { get; set; } = 268_435_456;
    public int FileRetentionDays { get; set; } = 7;
    public int PartialFileMaxAgeHours { get; set; } = 24;
    public int OrphanFinalFileMaxAgeHours { get; set; } = 1;
    public int FileCleanupIntervalMinutes { get; set; } = 60;
    public int FileCleanupBatchSize { get; set; } = 500;
    public string StoragePath { get; set; } = "data/imports";
    public bool WorkerEnabled { get; set; }
}
