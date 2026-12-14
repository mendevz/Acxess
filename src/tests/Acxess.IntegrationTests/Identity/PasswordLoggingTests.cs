using Acxess.Identity.Application.Features.ApplicationUser.Commands.Login;
using Acxess.Identity.Application.Features.Tenants.Commands.RegisterTenant;
using Destructurama;
using FluentAssertions;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Acxess.IntegrationTests.Identity;

// LoggingBehavior writes every request to the logs.
public class PasswordLoggingTests
{
    private const string Password = "not-for-the-logs";

    public static TheoryData<object> RequestsWithPassword => new()
    {
        new LoginCommand("owner", Password),
        new RegisterTenantCommand("Gym", "owner", "Owner", Password, "America/Mexico_City", null)
    };

    [Theory]
    [MemberData(nameof(RequestsWithPassword))]
    public void The_Password_Should_Not_Reach_The_Logs(object request)
    {
        var sink = new MemorySink();
        using var logger = new LoggerConfiguration().Destructure.UsingAttributes().WriteTo.Sink(sink).CreateLogger();

        logger.Information("{@Request}", request);

        sink.Text.Should().Contain("owner").And.NotContain(Password);
    }

    private sealed class MemorySink : ILogEventSink
    {
        public string Text { get; private set; } = "";
        public void Emit(LogEvent logEvent) => Text += logEvent.RenderMessage();
    }
}
