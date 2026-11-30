using Keyloop.Scheduler.Application.Tests.Fakes;
using Xunit;

namespace Keyloop.Scheduler.Application.Tests;

[Trait("Category", "Unit")]
public class AppointmentQueriesTests
{
    [Fact]
    // T5-12, FR-5
    public async Task Get__KnownId__ReturnsTheView()
    {
        var reader = new FakeAppointmentReader([]);
        var stored = TestBookings.StoredFor(TestBookings.Command());
        reader.Store(TestBookings.Key, stored);

        var view = await new AppointmentQueries(reader)
            .GetAsync(stored.Appointment.Id, TestContext.Current.CancellationToken);

        Assert.Equal(stored.Appointment, view);
    }

    [Fact]
    // T5-12, FR-5
    public async Task Get__UnknownId__ReturnsNull()
    {
        var reader = new FakeAppointmentReader([]);
        reader.Store(TestBookings.Key, TestBookings.StoredFor(TestBookings.Command()));

        var view = await new AppointmentQueries(reader)
            .GetAsync(Guid.CreateVersion7(), TestContext.Current.CancellationToken);

        Assert.Null(view);
    }
}
