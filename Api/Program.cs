var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(services =>
    new BookingStore(services.GetRequiredService<IConfiguration>()["Database"] ?? "bookings.db"));
builder.Services.AddProblemDetails();

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapGet("/rooms", (BookingStore store) => store.Rooms());

app.MapGet("/rooms/{roomId:long}/bookings", (long roomId, DateOnly day, BookingStore store) => store.Bookings(roomId, day));

app.MapPost("/rooms/{roomId:long}/bookings", (long roomId, BookingRequest request, BookingStore store, TimeProvider clock) =>
{
    var errors = request.Validate(clock.GetUtcNow());
    if (errors.Count > 0) return Results.ValidationProblem(errors);

    var (result, booking) = store.Book(roomId, request.BookedBy!.Trim(), request.Start!.Value, request.End!.Value);
    return result switch
    {
        BookingResult.Created => Results.Created($"/bookings/{booking!.Id}", booking),
        BookingResult.RoomNotFound => Results.Problem("This room does not exist.", statusCode: 404),
        _ => Results.Problem("This room is already booked at that time.", statusCode: 409),
    };
});

app.MapDelete("/bookings/{id:long}", (long id, BookingStore store) =>
    store.Cancel(id) ? Results.NoContent() : Results.NotFound());

app.Run();

public record BookingRequest(string? BookedBy, DateTimeOffset? Start, DateTimeOffset? End)
{
    private static readonly TimeSpan Longest = TimeSpan.FromHours(8);

    public Dictionary<string, string[]> Validate(DateTimeOffset now)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(BookedBy) || BookedBy.Length > 100) errors["bookedBy"] = ["Give a name of 100 characters or less."];
        if (Start is null || Start < now) errors["start"] = ["The start must be in the future."];
        if (End is null || End <= Start) errors["end"] = ["The end must be after the start."];
        else if (End - Start > Longest) errors["end"] = ["A booking cannot be longer than 8 hours."];
        return errors;
    }
}

public partial class Program;
