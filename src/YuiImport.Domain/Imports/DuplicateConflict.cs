using YuiImport.Domain.Enums;

namespace YuiImport.Domain.Imports;

public sealed record DuplicateConflict(
    string FieldName,
    DuplicateOrigin Origin,
    int? ConflictingRecordNumber,
    Guid? ConflictingJobId);
