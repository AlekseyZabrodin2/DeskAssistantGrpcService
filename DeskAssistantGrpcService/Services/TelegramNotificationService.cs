using DeskAssistant.Core.Models;
using DeskAssistant.Core.Services;
using DeskAssistantGrpcService.DataBase;
using DeskAssistantGrpcService.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NLog;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using ILogger = NLog.ILogger;

namespace DeskAssistantGrpcService.Services
{
    public class TelegramNotificationService : ITelegramNotificationService
    {
        TelegramBotClient _botClient;
        private readonly ChatId _chatId;
        private readonly ConnectionSettings _connectionSettings;
        private static readonly ILogger _logger = LogManager.GetCurrentClassLogger();
        private readonly IDbContextFactory<TasksDbContext> _contextFactory;
        private readonly IDbContextFactory<NotificationDbContext> _notificationContextFactory;


        public TelegramNotificationService(
            IOptions<ConnectionSettings> connectionSettings,
            IDbContextFactory<TasksDbContext> contextFactory,
            IDbContextFactory<NotificationDbContext> notificationContextFactory)
        {
            _connectionSettings = connectionSettings.Value;
            _contextFactory = contextFactory;
            _notificationContextFactory = notificationContextFactory;

            var botToken = _connectionSettings.BotClientToken;
            _chatId = long.Parse(_connectionSettings.BotChatId);
            _botClient = new TelegramBotClient(botToken);
        }




        public async Task NotifiTaskCompletedAsync(CalendarTaskModel notification)
        {
            throw new NotImplementedException();
        }

        public async Task NotifiTaskCreatedAsync(CalendarTaskModel notification)
        {
            try
            {
                var message = " *📝  DeskAssistant *\n" +
                             $" *______________________________*\n\n" +
                             $"🚀 *Новая задача создана!*\n" +
                             $" *______________________________*\n\n" +
                             $"📌  -   *{notification.Name}*\n\n" +
                             $"📄  -   *Описание:* {notification.Description}\n\n" +
                             $"🗓️  -   *Дата:* {notification.DueDate:dd.MM.yyyy}\n\n" +
                             $"📈  -   *Статус:* {notification.Status}" +
                             $" *______________________________*\n\n";

                await _botClient.SendMessage(
                    _chatId,
                    message,
                    parseMode: ParseMode.Markdown);

                _logger.Info($"Уведомление отправлено: {notification.Name}");
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Ошибка отправки уведомления в Telegram");
            }
        }

        public async Task NotificationAboutTasksAsync(CalendarTaskModel notification)
        {
            try
            {
                var message = " *📝  DeskAssistant *\n" +
                             $" *______________________________*\n\n" +
                             $"🚀 *Напоминание!*\n" +
                             $" *______________________________*\n\n" +
                             $"        * Задача на сегодня *\n\n" +
                             $"📌  -   *{notification.Name}*\n\n" +
                             $"📄  -   *Описание:* {notification.Description}\n\n" +
                             $"🗓️  -   *Дата:* {notification.DueDate:dd.MM.yyyy}\n\n" +
                             $"📈  -   *Статус:* {notification.Status}" +
                             $" *______________________________*\n\n";

                await _botClient.SendMessage(
                    _chatId,
                    message,
                    parseMode: ParseMode.Markdown);

                _logger.Info($"Напоминание отправлено: {notification.Name}");
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Ошибка отправки напоминания в Telegram");
            }
        }

        public async Task NotifyIfLunchMissingAsync()
        {
            try
            {
                var settings = await GetLunchCheckSettingsAsync();
                var isWeekend = DateTime.Now.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                if ((isWeekend && !settings.WeekendEnabled) ||
                    (!isWeekend && !settings.WeekdayEnabled))
                {
                    _logger.Info("Проверка обеда отключена в настройках, уведомление пропущено");
                    return;
                }

                var lunchDate = GetLunchCheckDate(DateTime.Now);

                await using var context = _contextFactory.CreateDbContext();

                var lunchExists = await context.Tasks.AnyAsync(task =>
                    task.DueDate == lunchDate &&
                    task.Category != null &&
                    (task.Category == "Обеды" ||
                     task.Name == "Заказ обеда" ||
                     task.Category.Contains("Обед")));

                if (lunchExists)
                {
                    _logger.Info($"Обед на {lunchDate:dd.MM.yyyy} уже есть, уведомление пропущено");
                    return;
                }

                var message =
                    "DeskAssistant\n" +
                    "______________________________\n\n" +
                    "Обед не заказан\n" +
                    $"На {lunchDate:dd.MM.yyyy} задачи с пометкой Обед нет.\n";

                await _botClient.SendMessage(_chatId, message);
                _logger.Info($"Уведомление об отсутствии обеда на {lunchDate:dd.MM.yyyy} отправлено");
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Ошибка проверки заказа обеда");
            }
        }

        public const string LunchTimesPrefix = "LunchTimes;";
        public static readonly TimeSpan DefaultLunchWeekdayTime = TimeSpan.FromHours(15);
        public static readonly TimeSpan DefaultLunchWeekendTime = TimeSpan.FromHours(19);

        public async Task<LunchCheckSettings> GetLunchCheckSettingsAsync()
        {
            await using var context = _notificationContextFactory.CreateDbContext();
            var setting = await context.Notifications
                .FirstOrDefaultAsync(notification => notification.Id == NotificationManagerService.LunchCheckSettingId);

            var parsed = ResolveLunchCheckSettings(setting?.NotificationTaskId);
            if (setting != null && !setting.IsEnabled && !HasExplicitDayFlags(setting.NotificationTaskId))
            {
                return parsed with
                {
                    WeekdayEnabled = false,
                    WeekendEnabled = false,
                    MasterEnabled = false
                };
            }

            return parsed with { MasterEnabled = parsed.WeekdayEnabled || parsed.WeekendEnabled };
        }

        public static LunchCheckSettings ResolveLunchCheckSettings(string? notificationTaskId)
        {
            var weekdayTime = DefaultLunchWeekdayTime;
            var weekendTime = DefaultLunchWeekendTime;
            var weekdayEnabled = true;
            var weekendEnabled = true;

            if (!string.IsNullOrWhiteSpace(notificationTaskId) &&
                notificationTaskId.StartsWith(LunchTimesPrefix, StringComparison.Ordinal))
            {
                var parts = notificationTaskId.Split(';');
                if (parts.Length >= 3 &&
                    TimeSpan.TryParse(parts[1], out var weekday) &&
                    TimeSpan.TryParse(parts[2], out var weekend))
                {
                    weekdayTime = weekday;
                    weekendTime = weekend;
                }

                if (parts.Length >= 5)
                {
                    if (bool.TryParse(parts[3], out var parsedWeekdayEnabled))
                        weekdayEnabled = parsedWeekdayEnabled;
                    if (bool.TryParse(parts[4], out var parsedWeekendEnabled))
                        weekendEnabled = parsedWeekendEnabled;
                }
            }

            return new LunchCheckSettings(weekdayTime, weekendTime, weekdayEnabled, weekendEnabled, weekdayEnabled || weekendEnabled);
        }

        private static bool HasExplicitDayFlags(string? notificationTaskId)
        {
            return !string.IsNullOrWhiteSpace(notificationTaskId) &&
                   notificationTaskId.StartsWith(LunchTimesPrefix, StringComparison.Ordinal) &&
                   notificationTaskId.Split(';').Length >= 5;
        }

        public sealed record LunchCheckSettings(
            TimeSpan WeekdayTime,
            TimeSpan WeekendTime,
            bool WeekdayEnabled,
            bool WeekendEnabled,
            bool MasterEnabled);

        public static DateOnly GetLunchCheckDate(DateTime now)
        {
            var today = DateOnly.FromDateTime(now);

            return today.DayOfWeek switch
            {
                DayOfWeek.Friday => today.AddDays(3),
                DayOfWeek.Saturday => today.AddDays(2),
                DayOfWeek.Sunday => today.AddDays(1),
                _ => today.AddDays(1)
            };
        }

        public async Task NotificationAboutBirthdaysAsync(BirthdaysEntity birthdays)
        {
            try
            {
                var message = $"🚀 *Напоминание!*\n" +
                            $" *______________________________*\n\n" +
                            $"🥳 * День рождения сегодня! *\n" +
                            $" * празднует - [ {birthdays.LastName} {birthdays.Name} ]*\n" +
                            $" *______________________________*\n\n" + 
                            " *📝  DeskAssistant *\n" +
                            $" *______________________________*\n\n";

                await _botClient.SendMessage(
                    _chatId,
                    message,
                    parseMode: ParseMode.Markdown);

                _logger.Info($"Напоминание о ДР отправлено: {birthdays.Id}");
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Ошибка отправки напоминания о ДР в Telegram");
            }
        }

        public async Task<List<CalendarTaskEntity>> GetAllTasksAsync()
        {
            using var context = _contextFactory.CreateDbContext();
            var response = await context.Tasks.ToListAsync();
            return response;
        }

        public async Task<List<CalendarTaskEntity>> GetTasksForTodayAsync()
        {
            var today = DateOnly.FromDateTime(DateTime.Today);

            using var context = _contextFactory.CreateDbContext();

            var response = await context.Tasks.Where(task => task.DueDate == today).ToListAsync();
            return response;
        }

        public Task<CalendarTaskEntity> AddTaskAsync(CalendarTaskEntity taskEntity)
        {
            throw new NotImplementedException();
        }

        public Task UpdateTaskAsync(CalendarTaskModel taskEntity, TaskStatusEnum status)
        {
            throw new NotImplementedException();
        }
    }
}
