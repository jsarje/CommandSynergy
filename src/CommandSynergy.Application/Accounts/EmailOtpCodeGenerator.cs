using System.Globalization;
using System.Security.Cryptography;

namespace CommandSynergy.Application.Accounts;

internal static class EmailOtpCodeGenerator
{
    private const int CodeLength = 6;

    internal static string GenerateCode()
    {
        return RandomNumberGenerator.GetInt32(1_000_000).ToString($"D{CodeLength}", CultureInfo.InvariantCulture);
    }
}
