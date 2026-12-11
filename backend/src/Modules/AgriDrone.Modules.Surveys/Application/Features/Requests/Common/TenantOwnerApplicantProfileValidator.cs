using System.Net.Mail;
using AgriDrone.IntegrationContracts.Identity;
using AgriDrone.SharedKernel.Domain;

namespace AgriDrone.Modules.Surveys.Application.Features.Requests.Common;

internal static class TenantOwnerApplicantProfileValidator
{
    public static bool IsComplete(TenantOwnerRequestReference owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        if (string.IsNullOrWhiteSpace(owner.FullName) ||
            owner.FullName.Trim().Length > 150 ||
            string.IsNullOrWhiteSpace(owner.Email) ||
            owner.Email.Trim().Length > 320 ||
            !MailAddress.TryCreate(owner.Email.Trim(), out var address) ||
            !string.Equals(
                address.Address,
                owner.Email.Trim(),
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return PhoneNumberNormalizer.IsValid(owner.Phone);
    }
}
