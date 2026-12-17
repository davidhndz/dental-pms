namespace DentalPMS.Api.Features.Clinical;

public sealed record CreateVisitNote(Guid AppointmentId, VisitNoteContent? Content);
public sealed record EditVisitNote(Guid ExpectedVersion, VisitNoteContent? Content);
public sealed record SignVisitNote(Guid ExpectedVersion);
public sealed record AddVisitNoteAddendum(Guid RequestId, string Content);

public sealed record VisitNoteResponse(
    Guid Id, Guid PatientId, Guid AppointmentId, DateTimeOffset VisitAt, string AppointmentType,
    string AuthorName, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid Version,
    VisitNoteContent Content, DateTimeOffset? SignedAt, string? SignedBy, bool CanEdit,
    IReadOnlyList<VisitNoteAddendumResponse> Addenda);

public sealed record VisitNoteAddendumResponse(Guid Id, string Content, DateTimeOffset CreatedAt, string AuthorName);
