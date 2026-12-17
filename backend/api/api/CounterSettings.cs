namespace Company.Function;

/// <summary>Throttle settings, read once at startup so a bad value fails the deploy, not each request.</summary>
public sealed record CounterSettings(int ThrottleWindowSeconds, string HashSalt)
{
    public const int DefaultThrottleWindowSeconds = 600;

    public static CounterSettings FromEnvironment(Func<string, string?> getSetting)
    {
        var windowSetting = getSetting("THROTTLE_WINDOW_SECONDS");
        var window = DefaultThrottleWindowSeconds;
        if (!string.IsNullOrWhiteSpace(windowSetting)
            && (!int.TryParse(windowSetting, out window) || window <= 0))
        {
            throw new InvalidOperationException(
                "THROTTLE_WINDOW_SECONDS must be a positive whole number of seconds.");
        }

        var salt = getSetting("HASH_SALT");
        if (string.IsNullOrWhiteSpace(salt))
        {
            throw new InvalidOperationException(
                "HASH_SALT must be set so visitor hashes cannot be reversed with a known salt.");
        }

        return new CounterSettings(window, salt);
    }
}
