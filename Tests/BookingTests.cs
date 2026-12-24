using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Xunit;

public sealed class BookingTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"bookings-{Guid.NewGuid()}.db");
    private readonly WebApplicationFactory<Program> _app;
    private readonly HttpClient _client;
    private readonly DateTimeOffset _day = new(DateTime.UtcNow.Date.AddDays(7), TimeSpan.Zero);

    public BookingTests()
    {
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host.UseSetting("Database", _file));
        _client = _app.CreateClient();
    }

    public void Dispose()
    {
        _app.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_file);
    }

    private Task<HttpResponseMessage> Book(double from, double to, long room = 1) =>
        _client.PostAsJsonAsync($"/rooms/{room}/bookings", new { bookedBy = "Ana", start = _day.AddHours(from), end = _day.AddHours(to) });

    [Fact]
    public async Task A_booking_appears_on_its_day()
    {
        Assert.Equal(HttpStatusCode.Created, (await Book(9, 10)).StatusCode);

        var bookings = await _client.GetFromJsonAsync<List<Booking>>($"/rooms/1/bookings?day={_day:yyyy-MM-dd}");
        Assert.Equal("Ana", Assert.Single(bookings!).BookedBy);
    }

    [Theory]
    [InlineData(9, 11)]
    [InlineData(8, 9.5)]
    [InlineData(10.5, 12)]
    [InlineData(9.5, 10)]
    [InlineData(8, 12)]
    public async Task An_overlap_is_refused(double from, double to)
    {
        await Book(9, 11);
        Assert.Equal(HttpStatusCode.Conflict, (await Book(from, to)).StatusCode);
    }

    [Fact]
    public async Task Bookings_can_follow_each_other_or_use_another_room()
    {
        await Book(9, 10);
        Assert.Equal(HttpStatusCode.Created, (await Book(10, 11)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Book(9, 10, room: 2)).StatusCode);
    }

    [Fact]
    public async Task Only_one_of_many_simultaneous_requests_wins()
    {
        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Book(9, 10))));

        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.Created);
        Assert.Equal(19, answers.Count(answer => answer.StatusCode == HttpStatusCode.Conflict));
    }

    [Theory]
    [InlineData(10, 9)]
    [InlineData(9, 9)]
    [InlineData(8, 17)]
    [InlineData(-240, -239)]
    public async Task Impossible_times_are_refused(double from, double to) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await Book(from, to)).StatusCode);

    [Fact]
    public async Task Different_time_zones_are_compared_correctly()
    {
        await Book(9, 10);
        var paris = TimeSpan.FromHours(1);
        var answer = await _client.PostAsJsonAsync("/rooms/1/bookings", new
        {
            bookedBy = "Tom",
            start = _day.AddHours(9).ToOffset(paris),
            end = _day.AddHours(10).ToOffset(paris),
        });
        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
    }

    [Fact]
    public async Task Cancelling_frees_the_room()
    {
        var location = (await Book(9, 10)).Headers.Location;
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync(location)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync(location)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Book(9, 10)).StatusCode);
    }

    [Fact]
    public async Task An_unknown_room_is_not_found() =>
        Assert.Equal(HttpStatusCode.NotFound, (await Book(9, 10, room: 99)).StatusCode);
}
