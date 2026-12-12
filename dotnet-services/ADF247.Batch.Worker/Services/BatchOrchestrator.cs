using System.Text.Json;
using ADF247.Api.Data;
using ADF247.Api.Models;
using ADF247.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace ADF247.Batch.Worker.Services;

public sealed class BatchOrchestrator(
    Adf247DbContext database,
    BatchTaskExecutionService taskExecutions,
    PlaAlfaLevelProvider plaAlfaLevels,
    CurrentAdf currentAdf,
    ILogger<BatchOrchestrator> logger)
{
    private static readonly TimeZoneInfo LocalTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Madrid");
    private const int SlotWindowMinutes = 30;
    private const DayOfWeek ItvExpiryWeekday = DayOfWeek.Monday;
    private const int ItvExpiryHour = 10;
    private const int ItvExpiryMinute = 0;
    private const int ItvWarningDays = 30;

    public async Task RunDueJobsAsync(DateTimeOffset utcNow, CancellationToken cancellationToken)
    {
        var configuration = await database.SystemConfigurations
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == 1, cancellationToken);
        if (configuration is null)
        {
            logger.LogWarning("Batch worker skipped scheduling because SystemConfiguration is missing.");
            return;
        }

        var localNow = TimeZoneInfo.ConvertTime(utcNow, LocalTimeZone);
        await RunManualRequestsAsync(configuration, localNow, cancellationToken);

        var weeklySlot = GetSlot(localNow, configuration.WeeklyRequestHour, configuration.WeeklyRequestMinute);
        if (localNow.DayOfWeek == (DayOfWeek)configuration.WeeklyRequestWeekday && IsWithinSlot(localNow, weeklySlot))
        {
            await RunWeeklyConvosAsync(configuration, localNow, weeklySlot, false, cancellationToken);
        }

        var dailySlot = GetSlot(localNow, configuration.DailyNotificationsHour, configuration.DailyNotificationsMinute);
        if (IsWithinSlot(localNow, dailySlot))
        {
            await RunDailyNotificationsAsync(localNow, dailySlot, false, cancellationToken);
        }

        var itvSlot = GetSlot(localNow, ItvExpiryHour, ItvExpiryMinute);
        if (localNow.DayOfWeek == ItvExpiryWeekday && IsWithinSlot(localNow, itvSlot))
        {
            await RunItvExpiryAsync(localNow, itvSlot, false, cancellationToken);
        }
    }

    private static DateTimeOffset GetSlot(DateTimeOffset localNow, int hour, int minute)
    {
        var local = new DateTime(localNow.Year, localNow.Month, localNow.Day, hour, minute, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, LocalTimeZone.GetUtcOffset(local));
    }

    private static bool IsWithinSlot(DateTimeOffset now, DateTimeOffset slot) =>
        now >= slot && now < slot.AddMinutes(SlotWindowMinutes);

    private async Task RunManualRequestsAsync(
        SystemConfiguration configuration,
        DateTimeOffset localNow,
        CancellationToken cancellationToken)
    {
        var request = await database.ManualBatchRunRequests
            .OrderBy(item => item.RequestedAt)
            .FirstOrDefaultAsync(item => !item.ProcessedAt.HasValue, cancellationToken);
        if (request is null)
            return;

        try
        {
            if (request.Runbook is "all" or "weekly-convos")
                await RunWeeklyConvosAsync(configuration, localNow, localNow, true, cancellationToken);
            if (request.Runbook is "all" or "daily-notifications")
                await RunDailyNotificationsAsync(localNow, localNow, true, cancellationToken);
            if (request.Runbook is "all" or "itv-expiry")
                await RunItvExpiryAsync(localNow, localNow, true, cancellationToken);
            request.ProcessedAt = DateTime.UtcNow;
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            request.ProcessedAt = DateTime.UtcNow;
            request.ErrorMessage = exception.Message;
            await database.SaveChangesAsync(cancellationToken);
            logger.LogError(exception, "Manual batch run request {RequestId} failed.", request.Id);
        }
    }

    private async Task RunWeeklyConvosAsync(
        SystemConfiguration configuration,
        DateTimeOffset localNow,
        DateTimeOffset slot,
        bool manual,
        CancellationToken cancellationToken)
    {
        const string taskName = "batch:GenerateAndNotifyWeeklyConvos";
        var executionId = await taskExecutions.TryStartAsync(
            taskName,
            slot,
            manual ? "GenerateAndNotifyWeeklyConvos started manually." : "GenerateAndNotifyWeeklyConvos started.",
            new { scheduledFor = slot.ToString("O"), manual },
            cancellationToken,
            manual ? 1 : SlotWindowMinutes,
            manual);
        if (!executionId.HasValue)
            return;

        try
        {
            var adfs = await database.Adfs.AsNoTracking().OrderBy(adf => adf.Number).ToListAsync(cancellationToken);
            var results = new List<object>();
            var failures = new List<string>();
            var generated = 0;
            var pending = 0;
            var succeeded = 0;
            try
            {
                foreach (var adf in adfs)
                {
                    currentAdf.AdfId = adf.Id;
                    try
                    {
                        var result = await GenerateWeeklyForCurrentAdfAsync(configuration, localNow, manual, cancellationToken);
                        generated += result.Generated;
                        pending += result.Pending;
                        if (result.Succeeded)
                            succeeded++;
                        results.Add(new { adf = adf.Number, status = result.Succeeded ? "succeeded" : "skipped", message = result.Message, details = result.Details });
                        logger.LogInformation("{BatchTask} ADF {AdfNumber}: {Message}", taskName, adf.Number, result.Message);
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        database.ChangeTracker.Clear();
                        failures.Add($"ADF {adf.Number}: {exception.Message}");
                        results.Add(new { adf = adf.Number, status = "failed", message = exception.Message });
                        logger.LogError(exception, "{BatchTask} failed for ADF {AdfNumber}.", taskName, adf.Number);
                    }
                }
            }
            finally
            {
                currentAdf.AdfId = null;
            }

            if (failures.Count > 0)
                throw new InvalidOperationException(string.Join(" | ", failures));

            if (succeeded == 0)
            {
                await taskExecutions.CompleteAsync(
                    executionId.Value,
                    "skipped",
                    "Cap ADF ha generat convocatòries (Pla Alfa sense configurar, sense risc o sense dades).",
                    new { adfs = results },
                    cancellationToken);
                return;
            }

            await taskExecutions.CompleteAsync(
                executionId.Value,
                "succeeded",
                $"Generated {generated} weekly convocatoria(s) across {succeeded} ADF(s) and queued the weekly availability notifications.",
                new { generated, pendingRecipients = pending, adfs = results },
                cancellationToken);
        }
        catch (Exception exception)
        {
            await taskExecutions.CompleteAsync(
                executionId.Value,
                "failed",
                $"GenerateAndNotifyWeeklyConvos failed: {exception.Message}",
                new { error = exception.Message },
                cancellationToken);
            throw;
        }
    }

    private sealed record WeeklyAdfResult(bool Succeeded, string Message, object? Details, int Generated, int Pending);

    private async Task<WeeklyAdfResult> GenerateWeeklyForCurrentAdfAsync(
        SystemConfiguration configuration,
        DateTimeOffset localNow,
        bool manual,
        CancellationToken cancellationToken)
    {
            var municipalities = await database.PlaAlfaMunicipalitySelections
                .AsNoTracking()
                .Select(item => item.Municipality)
                .ToListAsync(cancellationToken);
            if (municipalities.Count == 0)
            {
                const string message = "Pla Alfa no està configurat; no es generen convocatòries.";
                return new WeeklyAdfResult(false, message, null, 0, 0);
            }

            var level = await plaAlfaLevels.GetHighestLevelAsync(municipalities, manual, cancellationToken);
            if (!level.HasValue)
            {
                const string message = "No s'ha pogut determinar el nivell del Pla Alfa del dia en curs; no es generen convocatòries.";
                return new WeeklyAdfResult(false, message, null, 0, 0);
            }

            if (level.Value == 0)
            {
                const string message = "Pla alfa del dia en curs es de nivell 0, sense risc, no es generen convocatories";
                return new WeeklyAdfResult(false, message, new { plaAlfaLevel = level }, 0, 0);
            }

            var typeName = configuration.PviEnabled ? "PVI" : "Guardia";
            var convoType = await database.ConvoTypes.SingleOrDefaultAsync(
                type => type.Name == typeName,
                cancellationToken)
                ?? throw new InvalidOperationException($"No existeix el tipus de convocatòria '{typeName}'.");
            var ranges = level.Value <= 2
                ? new[] { (new TimeOnly(12, 0), new TimeOnly(16, 0)), (new TimeOnly(16, 0), new TimeOnly(20, 0)) }
                : new[] { (new TimeOnly(10, 0), new TimeOnly(14, 0)), (new TimeOnly(12, 0), new TimeOnly(16, 0)), (new TimeOnly(16, 0), new TimeOnly(21, 0)) };
            var nextMonday = GetNextMonday(DateOnly.FromDateTime(localNow.Date));
            var created = new List<Convocatoria>();

            for (var offset = 0; offset < 7; offset++)
            {
                var date = nextMonday.AddDays(offset);
                foreach (var (startTime, endTime) in ranges)
                {
                    var start = date.ToDateTime(startTime);
                    var end = date.ToDateTime(endTime);
                    var exists = await database.Convocatorias.AnyAsync(
                        item => item.ConvoTypeId == convoType.Id && item.StartTime == start,
                        cancellationToken);
                    if (exists)
                        continue;

                    var convocatoria = new Convocatoria
                    {
                        Date = date.ToDateTime(TimeOnly.MinValue),
                        Title = $"{convoType.Name} - {date:yyyy-MM-dd}",
                        UbiSortida = convoType.DefaultLocation ?? "Brigadas",
                        ConvoTypeId = convoType.Id,
                        StartTime = start,
                        FinalTime = end,
                        IsActive = true,
                        AutoAssignResponsable = false,
                        Sortida = false,
                    };
                    database.Convocatorias.Add(convocatoria);
                    created.Add(convocatoria);
                }
            }

            if (created.Count > 0)
            {
                await database.SaveChangesAsync(cancellationToken);
                var autoResponded = new List<string>();
                foreach (var convocatoria in created)
                    autoResponded.AddRange(await ApplyAvailabilityAsync(convocatoria, configuration, cancellationToken));
                await AutoResponseNotifier.QueueAsync(database, autoResponded, cancellationToken);
            }

            var weekEnd = nextMonday.AddDays(7).ToDateTime(TimeOnly.MinValue);
            var weekStart = nextMonday.ToDateTime(TimeOnly.MinValue);
            var pendingCarnets = await database.Users
                .Where(user => user.IsActive
                    && database.Convocatorias.Any(convocatoria =>
                        convocatoria.IsActive
                        && convocatoria.StartTime >= weekStart
                        && convocatoria.StartTime < weekEnd
                        && convocatoria.ConvoTypeId == convoType.Id
                        && !database.Respuestas.Any(response =>
                            response.ConvoId == convocatoria.Id
                            && response.UserNCarnet == user.NCarnet)))
                .Select(user => user.NCarnet)
                .ToListAsync(cancellationToken);

            var notificationId = await QueueConfigurationAsync(
                "availability-weekly",
                "weekly-response-request",
                null,
                null,
                pendingCarnets,
                cancellationToken);
            var details = new
            {
                plaAlfaLevel = level,
                convocatoriaType = typeName,
                generated = created.Count,
                pendingRecipients = pendingCarnets.Count,
                notificationId,
                nextMonday,
            };
            return new WeeklyAdfResult(true, $"Generated {created.Count} weekly convocatoria(s).", details, created.Count, pendingCarnets.Count);
    }

    private async Task RunDailyNotificationsAsync(
        DateTimeOffset localNow,
        DateTimeOffset slot,
        bool manual,
        CancellationToken cancellationToken)
    {
        const string taskName = "batch:DailyConvoNotifications";
        var executionId = await taskExecutions.TryStartAsync(
            taskName,
            slot,
            manual ? "DailyConvoNotifications started manually." : "DailyConvoNotifications started.",
            new { scheduledFor = slot.ToString("O"), manual },
            cancellationToken,
            manual ? 1 : SlotWindowMinutes,
            manual);
        if (!executionId.HasValue)
            return;

        try
        {
            var adfs = await database.Adfs.AsNoTracking().OrderBy(adf => adf.Number).ToListAsync(cancellationToken);
            var totalConvocatorias = 0;
            var totalUsers = 0;
            var totalQueued = 0;
            var failures = new List<string>();
            try
            {
                foreach (var adf in adfs)
                {
                    currentAdf.AdfId = adf.Id;
                    try
                    {
                        var (convocatoriaCount, userCount, queued) = await RunDailyForCurrentAdfAsync(localNow, cancellationToken);
                        totalConvocatorias += convocatoriaCount;
                        totalUsers += userCount;
                        totalQueued += queued;
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        database.ChangeTracker.Clear();
                        failures.Add($"ADF {adf.Number}: {exception.Message}");
                        logger.LogError(exception, "DailyConvoNotifications failed for ADF {AdfNumber}.", adf.Number);
                    }
                }
            }
            finally
            {
                currentAdf.AdfId = null;
            }

            if (failures.Count > 0)
                throw new InvalidOperationException(string.Join(" | ", failures));

            if (totalConvocatorias == 0)
            {
                await taskExecutions.CompleteAsync(
                    executionId.Value,
                    "skipped",
                    "No hi ha convocatòries actives per avui.",
                    null,
                    cancellationToken);
                return;
            }

            await taskExecutions.CompleteAsync(
                executionId.Value,
                "succeeded",
                $"DailyConvoNotifications completed. Queued {totalQueued} notification(s).",
                new { convocatoriaCount = totalConvocatorias, activeUserCount = totalUsers, queuedNotifications = totalQueued, adfCount = adfs.Count },
                cancellationToken);
            logger.LogInformation(
                "DailyConvoNotifications completed. Convocatorias: {ConvocatoriaCount}. ActiveUsers: {ActiveUserCount}. QueuedNotifications: {QueuedNotifications}.",
                totalConvocatorias,
                totalUsers,
                totalQueued);
        }
        catch (Exception exception)
        {
            await taskExecutions.CompleteAsync(
                executionId.Value,
                "failed",
                $"DailyConvoNotifications failed: {exception.Message}",
                new { error = exception.Message },
                cancellationToken);
            throw;
        }
    }

    private async Task<(int Convocatorias, int Users, int Queued)> RunDailyForCurrentAdfAsync(
        DateTimeOffset localNow,
        CancellationToken cancellationToken)
    {
            var todayStart = DateOnly.FromDateTime(localNow.Date).ToDateTime(TimeOnly.MinValue);
            var tomorrowStart = todayStart.AddDays(1);
            var convocatorias = await database.Convocatorias
                .Include(item => item.ConvoType)
                .Include(item => item.Responsable)
                .Where(item => item.IsActive && item.StartTime >= todayStart && item.StartTime < tomorrowStart)
                .OrderBy(item => item.StartTime)
                .ToListAsync(cancellationToken);
            if (convocatorias.Count == 0)
            {
                return (0, 0, 0);
            }

            var ids = convocatorias.Select(item => item.Id).ToArray();
            var responses = await database.Respuestas
                .Where(item => ids.Contains(item.ConvoId))
                .ToListAsync(cancellationToken);
            var users = await database.Users
                .Where(item => item.IsActive)
                .Select(item => item.NCarnet)
                .ToListAsync(cancellationToken);

            var queued = 0;
            foreach (var carnet in users)
            {
                var userResponses = responses.Where(response => response.UserNCarnet == carnet).ToArray();
                var confirmed = convocatorias
                    .Where(convocatoria => convocatoria.Sortida
                        && userResponses.Any(response => response.ConvoId == convocatoria.Id
                            && (response.Response || response.IsCustom)))
                    .ToArray();
                if (confirmed.Length == 1)
                {
                    if (await QueueConvocatoriaNotificationAsync(
                        confirmed[0],
                        "sortida-status",
                        "daily-sortida-status",
                        carnet,
                        cancellationToken) is not null)
                        queued++;
                }
                else if (confirmed.Length > 1)
                {
                    if (await QueueConfigurationAsync(
                        "convocatoria-multiple-today",
                        "daily-multiple-sortida-status",
                        null,
                        null,
                        [carnet],
                        cancellationToken) is not null)
                        queued++;
                }

                var unanswered = convocatorias
                    .Where(convocatoria => userResponses.All(response => response.ConvoId != convocatoria.Id))
                    .ToArray();
                if (unanswered.Length == 1)
                {
                    if (await QueueConvocatoriaNotificationAsync(
                        unanswered[0],
                        "response-request",
                        "daily-response-request",
                        carnet,
                        cancellationToken) is not null)
                        queued++;
                }
                else if (unanswered.Length > 1)
                {
                    if (await QueueConfigurationAsync(
                        "availability-multiple-today",
                        "daily-multiple-response-request",
                        null,
                        null,
                        [carnet],
                        cancellationToken) is not null)
                        queued++;
                }
            }

            return (convocatorias.Count, users.Count, queued);
    }

    private async Task<long?> QueueConvocatoriaNotificationAsync(
        Convocatoria convocatoria,
        string kind,
        string trigger,
        string carnet,
        CancellationToken cancellationToken)
    {
        var prefix = kind == "response-request" ? "availability" : "convocatoria";
        return await QueueConfigurationAsync(
            GetConfigurationKey(prefix, convocatoria),
            trigger,
            convocatoria,
            convocatoria.Id,
            [carnet],
            cancellationToken);
    }

    private async Task RunItvExpiryAsync(
        DateTimeOffset localNow,
        DateTimeOffset slot,
        bool manual,
        CancellationToken cancellationToken)
    {
        const string taskName = "batch:ItvExpiryReminder";
        var executionId = await taskExecutions.TryStartAsync(
            taskName,
            slot,
            manual ? "ItvExpiryReminder started manually." : "ItvExpiryReminder started.",
            new { scheduledFor = slot.ToString("O"), manual },
            cancellationToken,
            manual ? 1 : SlotWindowMinutes,
            manual);
        if (!executionId.HasValue)
            return;

        try
        {
            var adfs = await database.Adfs.AsNoTracking().OrderBy(adf => adf.Number).ToListAsync(cancellationToken);
            var today = DateOnly.FromDateTime(localNow.Date);
            var limit = today.AddDays(ItvWarningDays);
            var totalVehicles = 0;
            var totalQueued = 0;
            var failures = new List<string>();
            try
            {
                foreach (var adf in adfs)
                {
                    currentAdf.AdfId = adf.Id;
                    try
                    {
                        var vehicles = await database.Vehicles
                            .AsNoTracking()
                            .Where(vehicle => vehicle.AdfId == adf.Id && vehicle.ItvDate != null && vehicle.ItvDate <= limit)
                            .OrderBy(vehicle => vehicle.ItvDate)
                            .ToListAsync(cancellationToken);
                        if (vehicles.Count == 0)
                            continue;

                        var recipients = await (
                            from role in database.Roles
                            join user in database.Users on role.NCarnet equals user.NCarnet
                            where role.IsManteniment && user.IsActive
                            select user.NCarnet).Distinct().ToListAsync(cancellationToken);
                        if (recipients.Count == 0)
                        {
                            recipients = await (
                                from role in database.Roles
                                join user in database.Users on role.NCarnet equals user.NCarnet
                                where (role.IsCapOperatiu || role.IsCapColla) && user.IsActive
                                select user.NCarnet).Distinct().ToListAsync(cancellationToken);
                            logger.LogInformation("ItvExpiryReminder ADF {AdfNumber}: sense Manteniment, s'avisa Caps ({Count}).", adf.Number, recipients.Count);
                        }
                        if (recipients.Count == 0)
                            continue;

                        foreach (var vehicle in vehicles)
                        {
                            var days = vehicle.ItvDate!.Value.DayNumber - today.DayNumber;
                            var expired = days < 0;
                            var when = days switch
                            {
                                < 0 => $"li va caducar l'ITV fa {-days} {(days == -1 ? "dia" : "dies")}",
                                0 => "li caduca l'ITV avui",
                                1 => "li caduca l'ITV en 1 dia",
                                _ => $"li caduca l'ITV en {days} dies",
                            };
                            var body = $"Al vehicle {vehicle.Indicatiu} {when}. Revisa d'actualitzar-ho a la app o de demanar cita previa.";
                            if (await QueueConfigurationAsync(
                                expired ? "itv-expired-reminder" : "itv-expiry-reminder",
                                expired ? "itv-expired" : "itv-expiry",
                                null,
                                null,
                                recipients,
                                cancellationToken,
                                body) is not null)
                                totalQueued++;
                        }
                        totalVehicles += vehicles.Count;
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        database.ChangeTracker.Clear();
                        failures.Add($"ADF {adf.Number}: {exception.Message}");
                        logger.LogError(exception, "ItvExpiryReminder failed for ADF {AdfNumber}.", adf.Number);
                    }
                }
            }
            finally
            {
                currentAdf.AdfId = null;
            }

            if (failures.Count > 0)
                throw new InvalidOperationException(string.Join(" | ", failures));

            await taskExecutions.CompleteAsync(
                executionId.Value,
                totalQueued == 0 ? "skipped" : "succeeded",
                totalQueued == 0
                    ? "Cap vehicle amb la ITV prop de caducar o caducada."
                    : $"ItvExpiryReminder completed. Queued {totalQueued} notification(s) for {totalVehicles} vehicle(s).",
                new { vehicles = totalVehicles, queuedNotifications = totalQueued },
                cancellationToken);
        }
        catch (Exception exception)
        {
            await taskExecutions.CompleteAsync(
                executionId.Value,
                "failed",
                $"ItvExpiryReminder failed: {exception.Message}",
                new { error = exception.Message },
                cancellationToken);
            throw;
        }
    }

    private async Task<long?> QueueConfigurationAsync(
        string configurationKey,
        string trigger,
        Convocatoria? convocatoria,
        int? convocatoriaId,
        IReadOnlyCollection<string> recipientNCarnets,
        CancellationToken cancellationToken,
        string? bodyOverride = null)
    {
        if (recipientNCarnets.Count == 0)
            return null;

        var configuration = await database.MessagingConfigurations.SingleOrDefaultAsync(
            item => item.Key == configurationKey && item.Enabled,
            cancellationToken);
        if (configuration is null)
        {
            logger.LogWarning(
                "Batch notification was not queued because Messaging.Configuration {ConfigurationKey} is missing or disabled.",
                configurationKey);
            return null;
        }

        var payload = new Dictionary<string, string>
        {
            ["recipientNCarnets"] = string.Join(';', recipientNCarnets),
            ["notificationTrigger"] = trigger,
            ["dispatchBehavior"] = "explicit-recipients",
        };
        if (convocatoriaId.HasValue)
            payload["convocatoriaId"] = convocatoriaId.Value.ToString();
        if (currentAdf.AdfId.HasValue)
            payload["adfId"] = currentAdf.AdfId.Value.ToString();

        var notification = new MessagingNotification
        {
            ConfigurationId = configuration.Id,
            ConvocatoriaId = convocatoriaId,
            Trigger = trigger,
            Status = "queued",
            Title = RenderTemplate(configuration.TitleTemplate, convocatoria),
            Body = bodyOverride ?? RenderTemplate(configuration.BodyTemplate, convocatoria),
            PayloadJson = JsonSerializer.Serialize(payload),
            RequestedCount = 0,
            SuccessCount = 0,
            FailureCount = 0,
            CreatedAt = DateTime.UtcNow,
        };
        database.MessagingNotifications.Add(notification);
        await database.SaveChangesAsync(cancellationToken);
        return notification.Id;
    }

    private async Task<IReadOnlyCollection<string>> ApplyAvailabilityAsync(
        Convocatoria convocatoria,
        SystemConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var autoResponded = new List<string>();
        var end = convocatoria.FinalTime ?? convocatoria.StartTime.AddMinutes(1);
        var windows = await (
            from window in database.AvailabilityWindows
            join user in database.Users on window.UserNCarnet equals user.NCarnet
            where user.IsActive
                && window.FromDateTime < end
                && window.ToDateTime > convocatoria.StartTime
            select window).ToListAsync(cancellationToken);

        foreach (var group in windows.GroupBy(item => item.UserNCarnet))
        {
            var automaticResponse = AvailabilityResponsePolicy.Evaluate(convocatoria.StartTime, end, group);
            if (automaticResponse is null)
                continue;

            database.Respuestas.Add(new Respuesta
            {
                ConvoId = convocatoria.Id,
                UserNCarnet = group.Key,
                Response = automaticResponse.Response,
                IsCustom = automaticResponse.IsCustom,
                CustomText = automaticResponse.CustomText,
                FullHorari = automaticResponse.FullSchedule,
                AttendanceConfirmed = true,
                AttendanceJustified = false,
                Source = "auto-window",
                AutoAssignReason = automaticResponse.Reason,
            });
            autoResponded.Add(group.Key);
        }

        if (configuration.AutoCreateUnavailableForUsersWithoutWindow)
        {
            var coveredCarnets = windows.Select(item => item.UserNCarnet).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var usersWithoutWindow = await database.Users
                .Where(user => user.IsActive && !coveredCarnets.Contains(user.NCarnet))
                .Select(user => user.NCarnet)
                .ToListAsync(cancellationToken);
            foreach (var carnet in usersWithoutWindow)
            {
                autoResponded.Add(carnet);
                database.Respuestas.Add(new Respuesta
                {
                    ConvoId = convocatoria.Id,
                    UserNCarnet = carnet,
                    Response = false,
                    IsCustom = false,
                    FullHorari = false,
                    AttendanceConfirmed = true,
                    AttendanceJustified = false,
                    Source = "auto-no-window",
                    AutoAssignReason = "no-availability-window",
                });
            }
        }

        await database.SaveChangesAsync(cancellationToken);
        return autoResponded;
    }

    private static string GetConfigurationKey(string prefix, Convocatoria convocatoria)
    {
        var name = convocatoria.ConvoType?.Name ?? string.Empty;
        if (name.Contains("incendi", StringComparison.OrdinalIgnoreCase))
            return $"{prefix}-fire";
        if (name.Contains("setman", StringComparison.OrdinalIgnoreCase)
            || name.Contains("guardia", StringComparison.OrdinalIgnoreCase)
            || name.Contains("pvi", StringComparison.OrdinalIgnoreCase))
            return $"{prefix}-weekly";
        return $"{prefix}-today";
    }

    private static string RenderTemplate(string template, Convocatoria? convocatoria)
    {
        if (convocatoria is null)
            return template;

        var responsable = convocatoria.Responsable is null
            ? string.Empty
            : $"{convocatoria.Responsable.NCarnet} {convocatoria.Responsable.Name} {convocatoria.Responsable.LastName}".Trim();
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["convocatoria.title"] = convocatoria.Title,
            ["convocatoria.date"] = convocatoria.Date.ToString("dd/MM/yyyy"),
            ["convocatoria.startTime"] = convocatoria.StartTime.ToString("HH:mm"),
            ["convocatoria.endTime"] = convocatoria.FinalTime?.ToString("HH:mm") ?? string.Empty,
            ["convocatoria.location"] = convocatoria.UbiSortida,
            ["convocatoria.responsable"] = responsable,
            ["response.deadline"] = convocatoria.ResponseWindowMinutes is > 0
                ? $"{convocatoria.ResponseWindowMinutes} minuts"
                : convocatoria.StartTime.ToString("dd/MM/yyyy HH:mm"),
            ["fire.location"] = convocatoria.UbiSortida,
        };
        foreach (var (key, value) in values)
            template = template.Replace($"{{{{{key}}}}}", value, StringComparison.OrdinalIgnoreCase);
        return template;
    }

    private static DateOnly GetNextMonday(DateOnly date)
    {
        var daysUntilMonday = ((int)DayOfWeek.Monday - (int)date.DayOfWeek + 7) % 7;
        return date.AddDays(daysUntilMonday == 0 ? 7 : daysUntilMonday);
    }
}
