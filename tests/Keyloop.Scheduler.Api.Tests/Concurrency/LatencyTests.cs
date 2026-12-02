using System.Diagnostics;
using System.Globalization;
using System.Net;
using Keyloop.Scheduler.TestSupport;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests.Concurrency;

// NFR-4 as ADR 0009 decision 6 measures it: timed in process, one request at a time. The numbers
// are evidence for the machine that ran them, without a network between client and app. They are
// recorded, not asserted: this runs in the PR gate on shared runners, where a wall-clock threshold
// would fail a correct change. The verdict against the targets is in the artifact.
[Trait("Category", "Concurrency")]
public sealed class LatencyTests(PostgresFixture fixture) : ConcurrencyTest(fixture)
{
    // Half bookings and half reads.
    private const int WarmUpBookings = 10;
    private const int TimedBookings = 200;

    private const int BookingTargetP95Ms = 500;
    private const int ReadTargetP95Ms = 300;

    [Fact]
    // T8-14 (AC 8, V-42).
    public async Task Latency__TwoHundredBookingsAndReadsInSequence__AllSucceedAndP95Recorded()
    {
        UseApi();
        var bookings = await ArrangeBookingsAsync(WarmUpBookings + TimedBookings);

        foreach (var booking in bookings.Take(WarmUpBookings))
        {
            var (appointmentId, _) = await TimeBookingAsync(booking);
            await TimeReadAsync(appointmentId);
        }

        var ids = new List<string>(TimedBookings);
        var bookingMs = new List<double>(TimedBookings);
        foreach (var booking in bookings.Skip(WarmUpBookings))
        {
            // Only confirmed bookings count: a rejection fails the test.
            var (appointmentId, took) = await TimeBookingAsync(booking);
            ids.Add(appointmentId);
            bookingMs.Add(took.TotalMilliseconds);
        }

        var readMs = new List<double>(TimedBookings);
        foreach (var id in ids)
        {
            readMs.Add((await TimeReadAsync(id)).TotalMilliseconds);
        }

        var bookingTimings = Timings.Of(bookingMs);
        var readTimings = Timings.Of(readMs);
        await VerificationArtifact.WriteAsync("T8-14", new
        {
            WarmUpRequests = WarmUpBookings * 2,
            Booking = bookingTimings,
            BookingTargetP95Ms = BookingTargetP95Ms,
            BookingP95WithinTarget = bookingTimings.P95Ms < BookingTargetP95Ms,
            Read = readTimings,
            ReadTargetP95Ms = ReadTargetP95Ms,
            ReadP95WithinTarget = readTimings.P95Ms < ReadTargetP95Ms,
            BookingMs = bookingMs.Select(Timings.Round),
            ReadMs = readMs.Select(Timings.Round),
        });
        Assert.Equal(TimedBookings, bookingTimings.Count);
        Assert.Equal(TimedBookings, readTimings.Count);
    }

    // Free Oil Change slots, each for its own car: on the 12 open days from 2027-01-11 to
    // 2027-01-23, every hour from 08:00 to 17:00 takes two at D1 (two bays) and one at D2.
    private async Task<IReadOnlyList<string>> ArrangeBookingsAsync(int count)
    {
        var slots =
            from day in Enumerable.Range(11, 13).Select(dayOfMonth => new DateOnly(2027, 1, dayOfMonth))
            where day.DayOfWeek != DayOfWeek.Sunday
            from hour in Enumerable.Range(8, 10)
            from dealership in new[] { SeedIds.D1, SeedIds.D1, SeedIds.D2 }
            select (dealership, StartAt: string.Create(
                CultureInfo.InvariantCulture, $"{day:yyyy-MM-dd}T{hour:00}:00:00Z"));

        var bodies = new List<string>(count);
        foreach (var (dealership, startAt) in slots.Take(count))
        {
            var (customer, vehicle) = await TestData.AddCustomerWithVehicleAsync(Owner);
            bodies.Add(Body(customer, vehicle, dealershipId: dealership, startAt: startAt));
        }

        Assert.Equal(count, bodies.Count);
        return bodies;
    }

    // Timed from sending the request to having read the whole body.
    private async Task<(string AppointmentId, TimeSpan Took)> TimeBookingAsync(string body)
    {
        using var request = PostRequest(body, Guid.NewGuid().ToString());
        var clock = Stopwatch.StartNew();
        using var response = await Client.SendAsync(request, Cancellation);
        await response.Content.ReadAsStringAsync(Cancellation);
        var took = clock.Elapsed;

        var appointment = await IsCreatedAsync(response);
        return (appointment.GetProperty("id").GetString()!, took);
    }

    private async Task<TimeSpan> TimeReadAsync(string appointmentId)
    {
        var clock = Stopwatch.StartNew();
        using var response = await GetAsync($"/appointments/{appointmentId}");
        await response.Content.ReadAsStringAsync(Cancellation);
        var took = clock.Elapsed;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return took;
    }
}
