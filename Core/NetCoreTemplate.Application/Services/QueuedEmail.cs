using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using Hangfire;
using NetCoreTemplate.Domain.Entities;
using NetCoreTemplate.Domain.Interfaces;

namespace NetCoreTemplate.Application.Services;

internal static class QueuedEmail
{
    /// <summary>
    /// Bekleyen değişiklikleri kaydeder ve e-postayı Hangfire kuyruğuna atar.
    /// Gövde sıfırlama bağlantısı/doğrulama kodu içerdiği için iş kaydına yazılmaz.
    /// </summary>
    public static async Task SaveAndSendAsync(IUnitOfWork unitOfWork, string toEmail, string subject, string htmlString, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new { toEmail, subject });
        var jobLog = BackgroundJobLog.Create("EmailSenderJob", payload);
        await unitOfWork.BackgroundJobLogs.AddAsync(jobLog, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        try
        {
            EnqueueEmailJob(jobLog.Id, toEmail, subject, htmlString);
        }
        catch
        {
            // Kuyruk erişilemezse istek yine de başarılı döner; iş kaydı "Pending" kalır.
        }
    }

    private static void EnqueueEmailJob(Guid jobLogId, string toEmail, string subject, string htmlString)
    {
        var jobType = Type.GetType("NetCoreTemplate.Infrastructure.Jobs.EmailSenderJob, NetCoreTemplate.Infrastructure");
        if (jobType == null) return;

        var executeMethod = jobType.GetMethod("Execute", new[]
        {
            typeof(Guid), typeof(string), typeof(string), typeof(string), typeof(bool), typeof(CancellationToken)
        });
        if (executeMethod == null) return;

        var param = Expression.Parameter(jobType, "j");
        var callExpr = Expression.Call(
            param,
            executeMethod,
            Expression.Constant(jobLogId, typeof(Guid)),
            Expression.Constant(toEmail, typeof(string)),
            Expression.Constant(subject, typeof(string)),
            Expression.Constant(htmlString, typeof(string)),
            Expression.Constant(true, typeof(bool)),
            Expression.Constant(CancellationToken.None, typeof(CancellationToken))
        );

        var delegateType = typeof(Action<>).MakeGenericType(jobType);
        var lambda = Expression.Lambda(delegateType, callExpr, param);

        var enqueueMethod = typeof(BackgroundJob).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "Enqueue" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1)
            .MakeGenericMethod(jobType);

        enqueueMethod.Invoke(null, new object[] { lambda });
    }
}
