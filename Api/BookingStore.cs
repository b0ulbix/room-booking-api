using System.Globalization;
using Microsoft.Data.Sqlite;

public record Room(long Id, string Name, int Capacity);

public record Booking(long Id, long RoomId, string BookedBy, DateTimeOffset Start, DateTimeOffset End);

public enum BookingResult { Created, RoomNotFound, AlreadyTaken }

/// <summary>Saves rooms and bookings in SQLite. Times are stored in UTC.</summary>
public class BookingStore
{
    private readonly string _connectionString;

    public BookingStore(string file)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true }.ToString();

        using var connection = Open();
        using var command = Command(connection, """
            CREATE TABLE IF NOT EXISTS rooms (
                id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE, capacity INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS bookings (
                id INTEGER PRIMARY KEY, room_id INTEGER NOT NULL REFERENCES rooms (id),
                booked_by TEXT NOT NULL, starts_at INTEGER NOT NULL, ends_at INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS bookings_room_start ON bookings (room_id, starts_at);
            INSERT OR IGNORE INTO rooms (id, name, capacity) VALUES (1, 'Atlas', 4), (2, 'Nova', 10);
            """);
        command.ExecuteNonQuery();
    }

    public List<Room> Rooms()
    {
        using var connection = Open();
        using var command = Command(connection, "SELECT id, name, capacity FROM rooms ORDER BY name");
        using var reader = command.ExecuteReader();
        var rooms = new List<Room>();
        while (reader.Read()) rooms.Add(new Room(reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2)));
        return rooms;
    }

    public List<Booking> Bookings(long roomId, DateOnly day)
    {
        var from = new DateTimeOffset(day, TimeOnly.MinValue, TimeSpan.Zero);
        using var connection = Open();
        using var command = Command(connection, """
            SELECT id, room_id, booked_by, starts_at, ends_at FROM bookings
            WHERE room_id = $room AND starts_at < $to AND ends_at > $from ORDER BY starts_at
            """, ("$room", roomId), ("$from", from.ToUnixTimeSeconds()), ("$to", from.AddDays(1).ToUnixTimeSeconds()));
        using var reader = command.ExecuteReader();
        var bookings = new List<Booking>();
        while (reader.Read())
        {
            bookings.Add(new Booking(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2),
                DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(3)), DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(4))));
        }
        return bookings;
    }

    public (BookingResult Result, Booking? Booking) Book(long roomId, string bookedBy, DateTimeOffset start, DateTimeOffset end)
    {
        using var connection = Open();
        // This locks writes right away, so two people cannot both see the room as free.
        using var transaction = connection.BeginTransaction();

        if (Count(connection, "SELECT COUNT(*) FROM rooms WHERE id = $room", ("$room", roomId)) == 0)
            return (BookingResult.RoomNotFound, null);

        var (from, to) = (start.ToUnixTimeSeconds(), end.ToUnixTimeSeconds());
        // Two periods overlap when each one starts before the other ends.
        var overlaps = Count(connection,
            "SELECT COUNT(*) FROM bookings WHERE room_id = $room AND starts_at < $to AND ends_at > $from",
            ("$room", roomId), ("$from", from), ("$to", to));
        if (overlaps > 0) return (BookingResult.AlreadyTaken, null);

        var id = Count(connection, """
            INSERT INTO bookings (room_id, booked_by, starts_at, ends_at) VALUES ($room, $by, $from, $to) RETURNING id
            """, ("$room", roomId), ("$by", bookedBy), ("$from", from), ("$to", to));
        transaction.Commit();
        return (BookingResult.Created,
            new Booking(id, roomId, bookedBy, start.ToUniversalTime(), end.ToUniversalTime()));
    }

    public bool Cancel(long id)
    {
        using var connection = Open();
        using var command = Command(connection, "DELETE FROM bookings WHERE id = $id", ("$id", id));
        return command.ExecuteNonQuery() > 0;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static SqliteCommand Command(SqliteConnection connection, string sql, params (string Name, object Value)[] values)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        return command;
    }

    private static long Count(SqliteConnection connection, string sql, params (string, object)[] values)
    {
        using var command = Command(connection, sql, values);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }
}
