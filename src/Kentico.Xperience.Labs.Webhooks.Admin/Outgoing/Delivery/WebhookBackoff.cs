namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;

/// <summary>
/// Retry delays: exponential (base × 2^(attempt − 1)) up to a maximum, with ±20 % jitter so retries of many
/// deliveries spread out (pure, given the random value).
/// </summary>
internal static class WebhookBackoff
{
    public const double JITTER = 0.2;

    /// <summary>
    /// Delay before the attempt that follows failed attempt <paramref name="failedAttempt"/> (1 = first attempt).
    /// </summary>
    /// <param name="failedAttempt">Number of the attempt that failed.</param>
    /// <param name="baseDelay">Delay after the first attempt.</param>
    /// <param name="maxDelay">Longest delay (before jitter is applied, the result never exceeds it).</param>
    /// <param name="random">Value in [0, 1) that picks the jitter; 0.5 gives no jitter.</param>
    public static TimeSpan GetDelay(int failedAttempt, TimeSpan baseDelay, TimeSpan maxDelay, double random)
    {
        int exponent = Math.Clamp(failedAttempt - 1, 0, 30);
        double ms = Math.Min(maxDelay.TotalMilliseconds, baseDelay.TotalMilliseconds * Math.Pow(2, exponent));
        double factor = 1 + (JITTER * ((Math.Clamp(random, 0, 1) * 2) - 1));

        return TimeSpan.FromMilliseconds(Math.Min(maxDelay.TotalMilliseconds, ms * factor));
    }
}
