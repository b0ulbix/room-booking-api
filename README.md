# Room booking API

A small C# API to book meeting rooms, where two people can never get the same room at the same time. ASP.NET Core and SQLite.

## Run it

You need the .NET 10 SDK.

```bash
dotnet run --project Api --urls http://localhost:5080
```

```bash
curl http://localhost:5080/rooms
curl -X POST http://localhost:5080/rooms/1/bookings -H "Content-Type: application/json" \
  -d '{"bookedBy":"Ana","start":"2030-01-15T09:00:00Z","end":"2030-01-15T10:00:00Z"}'
```

| Method | Path | |
|---|---|---|
| GET | `/rooms` | List the rooms |
| GET | `/rooms/{id}/bookings?day=2030-01-15` | Bookings of a day, in UTC |
| POST | `/rooms/{id}/bookings` | Book, up to 8 hours |
| DELETE | `/bookings/{id}` | Cancel |

## The interesting part

Checking that a room is free and then saving the booking is not enough: two requests can both see it free. Here the check and the save happen in one transaction that locks writes first. A test sends 20 identical requests at once and expects exactly one to win.

Times are stored in UTC, so 9:00 in London and 10:00 in Paris count as the same moment.

## Tests

```bash
dotnet test Tests
```

## Limit

There is no login, so anyone who can reach the API can cancel a booking. It would need one before real use.

Built with the help of an AI coding tool (Claude Code).
