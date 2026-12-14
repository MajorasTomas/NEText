namespace NEText.Api.LinkPreviews;

public class LinkPreviewWorker : BackgroundService
{
    private readonly LinkPreviewQueue _queue;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<LinkPreviewWorker> _logger;

    public LinkPreviewWorker(LinkPreviewQueue queue, IServiceScopeFactory scopes, ILogger<LinkPreviewWorker> logger)
    {
        _queue = queue;
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var messageId in _queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<LinkPreviewService>().GenerateAsync(messageId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogInformation(ex, "No link preview for message {MessageId}", messageId);
            }
        }
    }
}
