using System.Globalization;

namespace Keyloop.Scheduler.Persistence;

/// <summary>
/// All the SQL, in one file (ADR 0007 rule 5). Every value is a parameter, except the lock timeout.
/// Ranges are built here, half-open (rule 6). The statement numbers are those of data-model §5.
/// <c>GetById</c> and <c>FindByKey</c> repeat their column list on purpose: no statement is
/// assembled from parts.
/// </summary>
internal static class Sql
{
    /// <summary>Fetch by ID (FR-5).</summary>
    public const string GetById = """
        SELECT a.id AS Id, a.status AS Status, a.customer_id AS CustomerId, a.vehicle_id AS VehicleId,
               a.dealership_id AS DealershipId,
               s.id AS ServiceTypeId, s.code AS ServiceTypeCode, s.name AS ServiceTypeName,
               b.id AS ServiceBayId, b.code AS ServiceBayCode,
               t.id AS TechnicianId, t.code AS TechnicianCode,
               a.start_at AS StartAtUtc, a.end_at AS EndAtUtc,
               a.request_fingerprint AS Fingerprint
        FROM appointment a
        JOIN service_type s ON s.id = a.service_type_id
        JOIN service_bay b ON b.id = a.service_bay_id
        JOIN technician t ON t.id = a.technician_id
        WHERE a.id = @Id
        """;

    /// <summary>Statements 1 and 7: the replay lookup and the key check under the lock.</summary>
    public const string FindByKey = """
        SELECT a.id AS Id, a.status AS Status, a.customer_id AS CustomerId, a.vehicle_id AS VehicleId,
               a.dealership_id AS DealershipId,
               s.id AS ServiceTypeId, s.code AS ServiceTypeCode, s.name AS ServiceTypeName,
               b.id AS ServiceBayId, b.code AS ServiceBayCode,
               t.id AS TechnicianId, t.code AS TechnicianCode,
               a.start_at AS StartAtUtc, a.end_at AS EndAtUtc,
               a.request_fingerprint AS Fingerprint
        FROM appointment a
        JOIN service_type s ON s.id = a.service_type_id
        JOIN service_bay b ON b.id = a.service_bay_id
        JOIN technician t ON t.id = a.technician_id
        WHERE a.idempotency_key = @Key
        """;

    /// <summary>Statement 2, the yes-or-no part.</summary>
    public const string ReferenceLinks = """
        SELECT EXISTS (SELECT 1 FROM customer WHERE id = @CustomerId) AS CustomerExists,
               EXISTS (SELECT 1 FROM vehicle WHERE id = @VehicleId) AS VehicleExists,
               EXISTS (SELECT 1 FROM vehicle WHERE id = @VehicleId AND customer_id = @CustomerId)
                   AS VehicleOwnedByCustomer
        """;

    /// <summary>Statement 2.</summary>
    public const string ServiceTypeById = """
        SELECT id AS Id, code AS Code, name AS Name, duration_minutes AS DurationMinutes
        FROM service_type
        WHERE id = @ServiceTypeId
        """;

    /// <summary>Statement 2.</summary>
    public const string DealershipById = """
        SELECT id AS Id, time_zone AS TimeZoneId
        FROM dealership
        WHERE id = @DealershipId
        """;

    /// <summary>Statement 2.</summary>
    public const string OpeningHoursForDay = """
        SELECT iso_day_of_week::int AS IsoDayOfWeek, opens_at AS OpensAt, closes_at AS ClosesAt
        FROM dealership_opening_hours
        WHERE dealership_id = @DealershipId AND iso_day_of_week = @IsoDayOfWeek
        """;

    /// <summary>Statement 3.</summary>
    public const string Bays = """
        SELECT id AS Id, code AS Code
        FROM service_bay
        WHERE dealership_id = @DealershipId
        """;

    /// <summary>Statement 3.</summary>
    public const string QualifiedTechnicians = """
        SELECT t.id AS Id, t.code AS Code
        FROM technician t
        JOIN technician_qualification q ON q.technician_id = t.id
        WHERE t.dealership_id = @DealershipId AND q.service_type_id = @ServiceTypeId
        """;

    public const string DealershipTimeZones = """
        SELECT id AS Id, time_zone AS TimeZoneId
        FROM dealership
        """;

    /// <summary>
    /// Statement 6, the dealership lock. It locks and reads nothing else (ADR 0005 rule 2). Run it
    /// with <c>QuerySingleAsync</c>, which fails if there is no row (data-model §10.1).
    /// </summary>
    public const string LockDealership = """
        SELECT 1 FROM dealership_booking_lock WHERE dealership_id = @DealershipId FOR UPDATE
        """;

    /// <summary>
    /// Statement 8: what is busy during the interval, at this dealership and, for the vehicle, anywhere.
    /// </summary>
    public const string Overlapping = """
        SELECT service_bay_id AS ServiceBayId, technician_id AS TechnicianId, vehicle_id AS VehicleId
        FROM appointment
        WHERE dealership_id = @DealershipId AND status = 'Confirmed'
          AND tstzrange(start_at, end_at, '[)') && tstzrange(@StartUtc, @EndUtc, '[)')
        UNION ALL
        SELECT service_bay_id, technician_id, vehicle_id
        FROM appointment
        WHERE vehicle_id = @VehicleId AND status = 'Confirmed'
          AND tstzrange(start_at, end_at, '[)') && tstzrange(@StartUtc, @EndUtc, '[)')
        """;

    /// <summary>Statement 9. <c>created_at</c> keeps its default.</summary>
    public const string InsertAppointment = """
        INSERT INTO appointment
          (id, customer_id, vehicle_id, service_type_id, dealership_id, service_bay_id, technician_id,
           start_at, end_at, status, idempotency_key, request_fingerprint)
        VALUES
          (@Id, @CustomerId, @VehicleId, @ServiceTypeId, @DealershipId, @ServiceBayId, @TechnicianId,
           @StartAtUtc, @EndAtUtc, 'Confirmed', @IdempotencyKey, @Fingerprint)
        """;

    /// <summary>
    /// The one value written into SQL text, because <c>SET</c> takes no parameter. It is a validated
    /// <see cref="int"/> from configuration, never input (ADR 0007 rules 2 and 5).
    /// </summary>
    public static string SetLockTimeout(int milliseconds) =>
        string.Create(CultureInfo.InvariantCulture, $"SET LOCAL lock_timeout = {milliseconds}");
}
