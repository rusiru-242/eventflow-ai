using EventFlow.Domain.Platform;
using EventFlow.Infrastructure.Notifications;
using FluentAssertions;

namespace EventFlow.UnitTests.Notifications;

/// <summary>Phase 09: preference resolution, retry delays, retention limits and e-mail rendering.</summary>
public class NotificationRulesTests
{
    private static NotificationPreference Pref(NotificationChannel channel, string type, bool enabled) =>
        new() { UserId = Guid.NewGuid(), Channel = channel, Type = type, Enabled = enabled };

    [Theory]
    [InlineData("approval.requested", true)]
    [InlineData("approval.decided", true)]
    [InlineData("registration.promoted", true)]
    [InlineData("event.cancelled", true)]
    [InlineData("reservation.held", false)]
    [InlineData("allocation.confirmed", false)]
    [InlineData("event.scheduled", false)]
    public void Defaults_send_in_app_for_everything_and_email_for_approvals_registrations_and_cancellations(string type, bool email)
    {
        NotificationCatalog.IsEnabled([], NotificationChannel.InApp, type).Should().BeTrue();
        NotificationCatalog.IsEnabled([], NotificationChannel.Email, type).Should().Be(email);
    }

    [Fact]
    public void An_exact_preference_beats_the_wildcard_which_beats_the_default()
    {
        var wildcardOff = new[] { Pref(NotificationChannel.Email, "*", false) };
        NotificationCatalog.IsEnabled(wildcardOff, NotificationChannel.Email, "approval.requested").Should().BeFalse();
        NotificationCatalog.IsEnabled(wildcardOff, NotificationChannel.InApp, "approval.requested").Should().BeTrue("other channels keep their defaults");

        var exactOn = new[] { Pref(NotificationChannel.Email, "approval.requested", true), Pref(NotificationChannel.Email, "*", false) };
        NotificationCatalog.IsEnabled(exactOn, NotificationChannel.Email, "approval.requested").Should().BeTrue();
        NotificationCatalog.IsEnabled(exactOn, NotificationChannel.Email, "approval.decided").Should().BeFalse();
    }

    [Fact]
    public void Every_type_has_an_audience_and_attendees_get_only_the_attendee_types()
    {
        NotificationCatalog.Audience.Keys.Should().BeEquivalentTo(NotificationCatalog.Types);
        NotificationCatalog.TypesFor(_ => false).Should().Equal("event.cancelled", "registration.cancelled", "registration.promoted");
        NotificationCatalog.TypesFor(_ => true).Should().Equal(NotificationCatalog.Types, "an administrator can receive every type");
        NotificationCatalog.TypesFor(p => p == "reservations.confirm").Should().Contain("reservation.held").And.NotContain("approval.requested");
    }

    [Fact]
    public void Retries_back_off_exponentially_up_to_the_maximum()
    {
        var options = new NotificationOptions { RetryBaseDelay = TimeSpan.FromSeconds(30), RetryMaxDelay = TimeSpan.FromMinutes(5) };
        options.Backoff(1).Should().Be(TimeSpan.FromSeconds(30));
        options.Backoff(2).Should().Be(TimeSpan.FromSeconds(60));
        options.Backoff(4).Should().Be(TimeSpan.FromSeconds(240));
        options.Backoff(5).Should().Be(TimeSpan.FromMinutes(5));
        options.Backoff(60).Should().Be(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void Retention_must_be_at_least_7_days()
    {
        NotificationOptions.Validate(new NotificationOptions()).Should().BeNull();
        new NotificationOptions().OutboxRetention.Should().Be(TimeSpan.FromDays(30));
        NotificationOptions.Validate(new NotificationOptions { OutboxRetention = TimeSpan.FromDays(7) }).Should().BeNull();
        NotificationOptions.Validate(new NotificationOptions { OutboxRetention = TimeSpan.FromDays(6) }).Should().Contain("7 days");
        NotificationOptions.Validate(new NotificationOptions { MaxAttempts = 0 }).Should().NotBeNull();
    }

    [Fact]
    public void Emails_encode_every_value_and_link_only_app_paths()
    {
        var mail = EmailTemplates.Render("a@example.test", "<b>Hi</b>", "Body & <script>x</script>", "/app/tickets", "https://app.example/");
        mail.Html.Should().Contain("&lt;b&gt;Hi&lt;/b&gt;").And.Contain("&lt;script&gt;").And.NotContain("<script>");
        mail.Html.Should().Contain("href=\"https://app.example/app/tickets\"");
        mail.Text.Should().Contain("https://app.example/app/tickets");

        EmailTemplates.Render("a@example.test", "t", "b", "//evil.example/x", "https://app.example").Html.Should().NotContain("evil");
        EmailTemplates.Render("a@example.test", "t", "b", "https://evil.example", "https://app.example").Text.Should().NotContain("evil");
    }
}
