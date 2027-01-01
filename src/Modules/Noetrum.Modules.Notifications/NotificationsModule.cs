using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Modules.Notifications.Api;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Data;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Notifications;

/// <summary>In-app notifications and email, driven by work item events from the outbox.</summary>
public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<NotificationsDbContext>(configuration, NotificationsDbContext.SchemaName, migrationOrder: 60);
        services.AddOptions<NotificationsOptions>()
            .BindConfiguration(NotificationsOptions.SectionName)
            .Validate(o => o.IsValid(),
                "Notifications settings are invalid: MaxGroupRecipients 0-1000, Retention at least 1 day; with Email:Enabled, set an https AppBaseUrl, a valid From address and Smtp:Host, and use Smtp:Security StartTls whenever a password is set.")
            .ValidateOnStart();

        services.TryAddScoped<NotificationService>();
        services.TryAddScoped<AnnouncementService>();
        services.TryAddScoped<NotificationDelivery>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IOutboxHandler, NotificationOutboxHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IOutboxHandler, ExpiryReminderOutboxHandler>());
        services.TryAddSingleton<IEmailSender, SmtpEmailSender>();
        services.TryAddSingleton<EmailDeliveryWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<EmailDeliveryWorker>());
        return services;
    }

    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder api)
    {
        // Each person's own notifications: any signed-in caller, scoped to themselves by the service.
        var mine = api.MapGroup("/me").WithTags("Notifications");

        mine.MapGet("/notifications", NotificationEndpoints.List)
            .WithName("ListMyNotifications")
            .WithSummary("Your notifications, newest first, with the unread count. Page with 'before'; 'unread=true' for unread only.")
            .AllowAnyAuthenticatedUser();

        mine.MapPost("/notifications/{id:guid}/read", NotificationEndpoints.MarkRead)
            .WithName("MarkNotificationRead")
            .WithSummary("Mark one of your notifications as read.")
            .AllowAnyAuthenticatedUser();

        mine.MapPost("/notifications/read-all", NotificationEndpoints.MarkAllRead)
            .WithName("MarkAllNotificationsRead")
            .WithSummary("Mark all your notifications as read.")
            .AllowAnyAuthenticatedUser();

        mine.MapGet("/notification-preferences", NotificationEndpoints.GetPreferences)
            .WithName("GetMyNotificationPreferences")
            .WithSummary("Which notification kinds you get by email, and in which language.")
            .AllowAnyAuthenticatedUser();

        mine.MapPut("/notification-preferences", NotificationEndpoints.UpdatePreferences)
            .WithName("UpdateMyNotificationPreferences")
            .WithSummary("Choose which notification kinds not to get by email. They still appear in the app.")
            .AllowAnyAuthenticatedUser();

        mine.MapPut("/notification-language", NotificationEndpoints.SetLanguage)
            .WithName("SetMyNotificationLanguage")
            .WithSummary("Choose the language your notifications and emails are written in. Earlier notifications stay as they are.")
            .AllowAnyAuthenticatedUser();

        var announcements = api.MapGroup("/announcements").WithTags("Announcements");

        announcements.MapGet("/current", AnnouncementEndpoints.ListCurrent)
            .WithName("ListCurrentAnnouncements")
            .WithSummary("Announcements meant for you now, outages first. Those for staff are left out unless your permissions reach tickets beyond your own.")
            .AllowAnyAuthenticatedUser();

        announcements.MapGet("/", AnnouncementEndpoints.List)
            .WithName("ListAnnouncements")
            .WithSummary("The newest 100 announcements, including those that are over or still to come.")
            .RequirePermission(CorePermissions.AnnouncementsManage);

        announcements.MapPost("/", AnnouncementEndpoints.Create)
            .WithName("CreateAnnouncement")
            .WithSummary("Announce something to everyone or to staff, now or from a later time.")
            .RequirePermission(CorePermissions.AnnouncementsManage);

        announcements.MapPut("/{id:guid}", AnnouncementEndpoints.Update)
            .WithName("UpdateAnnouncement")
            .WithSummary("Change an announcement, or end it by setting showUntil. Needs If-Match.")
            .RequirePermission(CorePermissions.AnnouncementsManage);

        announcements.MapDelete("/{id:guid}", AnnouncementEndpoints.Delete)
            .WithName("DeleteAnnouncement")
            .WithSummary("Delete an announcement. Needs If-Match.")
            .RequirePermission(CorePermissions.AnnouncementsManage);

        return api;
    }
}
