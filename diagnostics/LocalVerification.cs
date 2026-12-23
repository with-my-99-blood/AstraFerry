using System;
using Windows.Foundation.Metadata;
using Windows.Security.Credentials.UI;

internal static class LocalVerification
{
    // Availability only. Do not open UI, try a credential or change a session.
    private static string Availability()
    {
        try
        {
            var task = UserConsentVerifier.CheckAvailabilityAsync().AsTask();
            return task.Wait(5000) ? task.Result.ToString() : "TimedOut";
        }
        catch (Exception ex)
        {
            return "Unknown-0x" + ex.GetBaseException().HResult.ToString("X8");
        }
    }

    private static string CompanionMetadata()
    {
        try
        {
            return ApiInformation.IsTypePresent(
                "Windows.Security.Authentication.Identity.Provider.SecondaryAuthenticationFactorRegistration")
                ? "true" : "false";
        }
        catch (Exception) { return "null"; }
    }

    private static void Main()
    {
        Console.WriteLine("{\"LocalAppVerification\":\"" + Availability() +
            "\",\"DeprecatedCompanionTypePresent\":" + CompanionMetadata() + "}");
    }
}
