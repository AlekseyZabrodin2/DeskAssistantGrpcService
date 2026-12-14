using DeskAssistantGrpcService.Services;
using NLog;
using ILogger = NLog.ILogger;

namespace DeskAssistantGrpcService.Helpers
{
    public class LunchOrderCheckService : BackgroundService
    {
        private readonly TelegramNotificationService _telegramService;
        private static readonly ILogger _logger = LogManager.GetCurrentClassLogger();
        private DateTime? _lastRunSlot;

        public LunchOrderCheckService(TelegramNotificationService telegramService)
        {
            _telegramService = telegramService;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.Info("Проверка заказа обеда запущена");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var now = DateTime.Now;
                    var settings = await _telegramService.GetLunchCheckSettingsAsync();
                    var isWeekend = now.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                    var dayEnabled = isWeekend ? settings.WeekendEnabled : settings.WeekdayEnabled;

                    if (dayEnabled)
                    {
                        var scheduled = isWeekend ? settings.WeekendTime : settings.WeekdayTime;
                        var slot = now.Date + new TimeSpan(scheduled.Hours, scheduled.Minutes, 0);

                        if (now >= slot && _lastRunSlot != slot)
                        {
                            _lastRunSlot = slot;
                            _logger.Info($"Проверка обеда по расписанию: {slot:dd.MM.yyyy HH:mm}");
                            await _telegramService.NotifyIfLunchMissingAsync();
                        }
                    }

                    await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Ошибка проверки заказа обеда");
                    await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                }
            }
        }
    }
}
