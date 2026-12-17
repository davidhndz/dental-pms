namespace DentalPMS.Api.Features.Clinical;

public sealed class VisitNoteAddendum
{
    public Guid Id { get; init; }
    public Guid NoteId { get; init; }
    public Guid AuthorId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public required string Content { get; init; }
}
