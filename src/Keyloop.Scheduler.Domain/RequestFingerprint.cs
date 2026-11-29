using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Keyloop.Scheduler.Domain;

// Contract §6. Stored fingerprints are compared on every retry, so any change to this layout needs
// a new tag. Otherwise a retry of an older booking would look like a different request.
public static class RequestFingerprint
{
    private const string LayoutTag = "keyloop-booking-v1";

    public static byte[] Compute(
        Guid customerId, Guid vehicleId, Guid serviceTypeId, Guid dealershipId, DateTimeOffset startAt)
    {
        // "D" is lower case and hyphenated. The start is in UTC, so every offset gives the same hash.
        var canonical = string.Join(
            '\n',
            LayoutTag,
            customerId.ToString("D"),
            vehicleId.ToString("D"),
            serviceTypeId.ToString("D"),
            dealershipId.ToString("D"),
            startAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));

        return SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
    }
}
