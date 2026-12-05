
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using WTelegram;
using TL;

namespace TgTracker
{
    internal static class Program
    {
        // твои креды
        private const int ApiId = 2040;
        private const string ApiHash = "b18441a1ff607e10a989891a5462e627";
        private const string PhoneNumber = "+79964247258"; // Твой номер

        // цель — @username без собачки
        private const string TargetUsername = "";

        private const string LogPath = "telegram_online.log";
        private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

        private static Client? _client;
        private static User? _targetUser;

        private static bool _wasOnlineLastCheck = false;
        private static DateTime _lastSeenFallback = DateTime.MinValue;

        private static async Task Main()
        {
            try
            {
                _client = new Client(config =>
                {
                    switch (config)
                    {
                        case "api_id": return ApiId.ToString();
                        case "api_hash": return ApiHash;
                        case "phone_number": return PhoneNumber;
                        case "verification_code":
                            Console.Write("Код из телеги: ");
                            return Console.ReadLine() ?? "";
                        case "password":
                            Console.Write("Пароль 2FA: ");
                            return Console.ReadLine() ?? "";
                        default: return null;
                    }
                });

                Console.WriteLine("Логинимся...");
                var me = await _client.LoginUserIfNeeded();
                Console.WriteLine($"Залогинились как {me.first_name} (@{me.username})");
                Console.WriteLine($"Ищем @{TargetUsername}...");
                try
                {
                    // Автоматически убираем @
                    string cleanUsername = TargetUsername.TrimStart('@');
                    var resolved = await _client.Contacts_ResolveUsername(cleanUsername);

                    // Достаем юзера из словаря (фикс CS1061)
                    _targetUser = resolved.users.Values.OfType<User>().FirstOrDefault();

                    if (_targetUser == null)
                    {
                        Console.WriteLine($"[ОШИБКА] Юзер не найден в базе. Возможно, это канал, бот или закрытый аккаунт.");
                        Console.WriteLine($"[ДЕБАГ] Что вернул сервер: Users: {resolved.users.Count}, Chats: {resolved.chats.Count}");

                        // Если это канал/группа
                        if (resolved.chats.Count > 0)
                        {
                            Console.WriteLine($"[ДЕБАГ] Это канал/группа. У них нет статуса 'в сети'.");
                        }
                        return;
                    }

                    Console.WriteLine($"Цель: {_targetUser.first_name} (ID: {_targetUser.id})");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ОШИБКА ПОИСКА] Телеграм отказал: {ex.Message}");
                    return;
                }

                Console.WriteLine("Мониторинг...");
                await MonitorLoop();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"FATAL: {ex.Message}");
            }
        }

        private static async Task MonitorLoop()
        {
            while (true)
            {
                var now = DateTime.Now;
                try
                {
                    // Дёргаем напрямую, чтобы не было кеша
                    var users = await _client!.Users_GetUsers(new InputUser(_targetUser!.id, _targetUser.access_hash));

                    // Извлекаем из массива (фикс CS1061)
                    var user = users.OfType<User>().FirstOrDefault(u => u.id == _targetUser.id);

                    if (user?.status != null)
                    {
                        var line = BuildLine(now, user.status);
                        Console.WriteLine(line);
                        await File.AppendAllTextAsync(LogPath, line + Environment.NewLine);
                    }
                    else
                    {
                        Console.WriteLine($"{now:yyyy-MM-dd HH:mm:ss} СТАТУС NULL (скрыт или ошибка)");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"{now:yyyy-MM-dd HH:mm:ss} ERROR: {ex.Message}");
                }

                await Task.Delay(PollInterval);
            }
        }

        private static string BuildLine(DateTime now, UserStatus status)
        {
            if (status is UserStatusOnline)
            {
                _wasOnlineLastCheck = true;
                return $"{now:yyyy-MM-dd HH:mm:ss} ОНЛАЙН.";
            }

            if (status is UserStatusOffline offline)
            {
                _wasOnlineLastCheck = false;
                var lastSeen = offline.was_online.ToLocalTime();
                var gap = now - lastSeen;
                if (gap < TimeSpan.Zero) gap = TimeSpan.Zero;
                return $"{now:yyyy-MM-dd HH:mm:ss} ОФЛАЙН. Последний заход: {lastSeen:yyyy-MM-dd HH:mm:ss}. Пробел: {FormatGap(gap)}.";
            }

            if (status is UserStatusRecently)
            {
                if (_wasOnlineLastCheck)
                {
                    _lastSeenFallback = now;
                    _wasOnlineLastCheck = false;
                }

                if (_lastSeenFallback != DateTime.MinValue)
                {
                    var gap = now - _lastSeenFallback;
                    return $"{now:yyyy-MM-dd HH:mm:ss} ОФЛАЙН (Недавно). Пойман выход: {_lastSeenFallback:yyyy-MM-dd HH:mm:ss}. Прошло: {FormatGap(gap)}.";
                }
                return $"{now:yyyy-MM-dd HH:mm:ss} ОФЛАЙН (Недавно). Ждем активность...";
            }

            if (status is UserStatusLastWeek)
                return $"{now:yyyy-MM-dd HH:mm:ss} ОФЛАЙН (Был на этой неделе).";

            if (status is UserStatusLastMonth)
                return $"{now:yyyy-MM-dd HH:mm:ss} ОФЛАЙН (Был в этом месяце).";

            // Фикс CS0246: ловим пустой статус по имени класса
            if (status.GetType().Name == "UserStatusEmpty")
                return $"{now:yyyy-MM-dd HH:mm:ss} ОФЛАЙН (Статус скрыт навсегда).";

            return $"{now:yyyy-MM-dd HH:mm:ss} ОФЛАЙН (Неизвестный статус: {status.GetType().Name}).";
        }

        
        private static string FormatGap(TimeSpan gap)
        {
            if (gap.TotalDays >= 1) return $"{(int)gap.TotalDays} д. {gap.Hours} ч. {gap.Minutes} мин.";
            if (gap.TotalHours >= 1) return $"{(int)gap.TotalHours} ч. {gap.Minutes} мин. {gap.Seconds} сек.";
            if (gap.TotalMinutes >= 1) return $"{(int)gap.TotalMinutes} мин. {gap.Seconds} сек.";
            return $"{gap.Seconds} сек.";
        }
    }
}