using Acxess.Identity.Application.Features.ApplicationUser.Commands.Login;
using Acxess.Identity.Application.Features.Tenants.Commands.RegisterTenant;
using Acxess.Membership.Application.Features.Members.Commands;
using Destructurama;
using FluentAssertions;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Acxess.IntegrationTests.Infrastructure;

// LoggingBehavior writes every request to the logs.
public class SensitiveDataLoggingTests
{
    private const string Secret = "not-for-the-logs";

    public static TheoryData<object> SensitiveRequests => new()
    {
        new LoginCommand("owner", Secret),
        new RegisterTenantCommand("Gym", "owner", "Owner", Secret, "America/Mexico_City", null),
        new UpdateMemberPhotoCommand(1, Secret),
        new RenewMemberCommand(1, 1, [], 1, 1m, [], 1, Guid.Empty, Secret)
    };

    [Theory]
    [MemberData(nameof(SensitiveRequests))]
    public void Passwords_And_Photos_Should_Not_Reach_The_Logs(object request)
    {
        var sink = new MemorySink();
        using var logger = new LoggerConfiguration().Destructure.UsingAttributes().WriteTo.Sink(sink).CreateLogger();

        logger.Information("{@Request}", request);

        sink.Text.Should().Contain(request.GetType().Name).And.NotContain(Secret);
    }

    private sealed class MemorySink : ILogEventSink
    {
        public string Text { get; private set; } = "";
        public void Emit(LogEvent logEvent) => Text += logEvent.RenderMessage();
    }
}
