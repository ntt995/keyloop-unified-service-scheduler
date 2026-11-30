namespace Keyloop.Scheduler.Application;

/// <summary>What a lookup by idempotency key finds: the appointment and its request fingerprint.</summary>
public sealed record StoredBooking(AppointmentView Appointment, byte[] Fingerprint);
