namespace ChangeRequests.Api.Infrastructure;

public sealed class MetricsStore
{
    private readonly object _gate = new();
    private readonly Queue<RequestSample> _requests = new();
    public double LastSqlMs { get; private set; }

    public void AddRequest(string route, double milliseconds)
    {
        lock (_gate)
        {
            _requests.Enqueue(new RequestSample(DateTime.UtcNow, route, milliseconds));
            while (_requests.Count > 500)
            {
                _requests.Dequeue();
            }
        }
    }

    public void SetSql(double milliseconds)
    {
        LastSqlMs = milliseconds;
    }

    public MetricsSnapshot Snapshot()
    {
        lock (_gate)
        {
            var minuteAgo = DateTime.UtcNow.AddMinutes(-1);
            var recent = _requests.Where(item => item.At >= minuteAgo).ToList();
            return new MetricsSnapshot
            {
                RequestsLastMinute = recent.Count,
                RequestsPerSecond = Math.Round(recent.Count / 60d, 2),
                AverageResponseMs = recent.Count == 0 ? 0 : Math.Round(recent.Average(item => item.Milliseconds), 2),
                LastResponseMs = _requests.Count == 0 ? 0 : Math.Round(_requests.Last().Milliseconds, 2),
                LastSqlMs = Math.Round(LastSqlMs, 2)
            };
        }
    }

    private sealed record RequestSample(DateTime At, string Route, double Milliseconds);
}

public sealed class MetricsSnapshot
{
    public int RequestsLastMinute { get; set; }
    public double RequestsPerSecond { get; set; }
    public double AverageResponseMs { get; set; }
    public double LastResponseMs { get; set; }
    public double LastSqlMs { get; set; }
}
