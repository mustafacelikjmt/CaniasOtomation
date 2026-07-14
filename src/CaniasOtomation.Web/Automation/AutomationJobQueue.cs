using System.Collections.Concurrent;
using System.Threading.Channels;
using CaniasOtomation.Web.Contracts;

namespace CaniasOtomation.Web.Automation;

public sealed class AutomationJobQueue(
    CaniasAutomationService automation,
    ILogger<AutomationJobQueue> logger) : BackgroundService
{
    private readonly Channel<AutomationJob> _queue = Channel.CreateUnbounded<AutomationJob>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly ConcurrentDictionary<Guid, AutomationJob> _jobs = new();

    public async ValueTask<AutomationJobResponse> EnqueueAsync(
        AutomationWork work,
        CancellationToken cancellationToken)
    {
        var job = new AutomationJob(work);
        _jobs[job.Id] = job;
        await _queue.Writer.WriteAsync(job, cancellationToken);
        return job.Snapshot();
    }

    public bool TryGet(Guid id, out AutomationJobResponse? response)
    {
        if (_jobs.TryGetValue(id, out var job))
        {
            response = job.Snapshot();
            return true;
        }

        response = null;
        return false;
    }

    public bool TryCancel(Guid id)
    {
        if (!_jobs.TryGetValue(id, out var job) || job.IsTerminal)
            return false;

        job.Cancellation.Cancel();
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var job in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                if (job.Cancellation.IsCancellationRequested)
                {
                    job.Cancel();
                    continue;
                }

                using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                    stoppingToken, job.Cancellation.Token);

                try
                {
                    job.Start();
                    await automation.ExecuteAsync(job.Work, job.Report, linked.Token);
                    job.Complete();
                }
                catch (OperationCanceledException) when (linked.IsCancellationRequested)
                {
                    job.Cancel();
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Canias otomasyon işi {JobId} başarısız oldu.", job.Id);
                    job.Fail(ToSafeMessage(exception));
                }
                finally
                {
                    job.ClearSensitiveData();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Uygulama kapanırken kuyruk okuyucusunun iptal edilmesi normaldir.
        }
    }

    private static string ToSafeMessage(Exception exception) => exception switch
    {
        CaniasAutomationException known => known.Message,
        _ => "Otomasyon tamamlanamadı. Canias ekranı veya bağlantı beklenen durumda olmayabilir."
    };

    private sealed class AutomationJob(AutomationWork work)
    {
        private readonly object _sync = new();
        private readonly int _totalCopies = work.CopyCount;
        private AutomationWork? _work = work;
        private AutomationJobState _state = AutomationJobState.Queued;
        private string _message = "Sırada bekliyor";
        private int _completedCopies;
        private DateTimeOffset? _finishedAt;

        public Guid Id { get; } = Guid.NewGuid();
        public DateTimeOffset CreatedAt { get; } = DateTimeOffset.UtcNow;
        public CancellationTokenSource Cancellation { get; } = new();
        public AutomationWork Work => _work ?? throw new InvalidOperationException("İş verisi temizlendi.");
        public bool IsTerminal => _state is AutomationJobState.Completed or AutomationJobState.Failed or AutomationJobState.Cancelled;

        public void Start() => Set(AutomationJobState.Running, "Canias oturumu açılıyor");
        public void Report(int completed, string message)
        {
            lock (_sync)
            {
                _completedCopies = completed;
                _message = message;
            }
        }

        public void Complete() => Set(
            AutomationJobState.Completed,
            "Tüm kopyalamalar tamamlandı ve Canias oturumu kapatıldı",
            finish: true);
        public void Cancel() => Set(AutomationJobState.Cancelled, "İş iptal edildi", finish: true);
        public void Fail(string message) => Set(AutomationJobState.Failed, message, finish: true);
        public void ClearSensitiveData() => _work = null;

        public AutomationJobResponse Snapshot()
        {
            lock (_sync)
            {
                return new AutomationJobResponse(
                    Id, _state, _message, _completedCopies, _totalCopies, CreatedAt, _finishedAt);
            }
        }

        private void Set(AutomationJobState state, string message, bool finish = false)
        {
            lock (_sync)
            {
                _state = state;
                _message = message;
                if (finish) _finishedAt = DateTimeOffset.UtcNow;
            }
        }
    }
}
