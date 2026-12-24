using System.Xml.Linq;
using NOVA.Contracts.Windows;
using Xunit;

namespace NOVA.Windows.Tests;

public sealed class WindowsNotificationAdapterTests
{
    [Fact]
    public async Task Show_passes_validated_content_to_presenter()
    {
        var presenter = new FakeToastPresenter();
        var adapter = new WindowsNotificationAdapter(new FakeWindowsPlatformProbe(), presenter);

        var result = await adapter.ShowAsync(new NotificationRequest("  Reminder  ", "  Task complete  "));

        Assert.True(result.Outcome.IsSuccess);
        Assert.True(result.Accepted);
        Assert.Single(presenter.Presented);
        Assert.Equal("Reminder", presenter.Presented[0].Title);
        Assert.Equal("Task complete", presenter.Presented[0].Body);
    }

    [Theory]
    [InlineData("", "body")]
    [InlineData(" ", "body")]
    [InlineData("title", "body\nsecond line")]
    [InlineData("title\u0007", "body")]
    public async Task Show_rejects_invalid_content(string title, string body)
    {
        var presenter = new FakeToastPresenter();
        var adapter = new WindowsNotificationAdapter(new FakeWindowsPlatformProbe(), presenter);

        var result = await adapter.ShowAsync(new NotificationRequest(title, body));

        Assert.Equal(WindowsAdapterStatus.Failed, result.Outcome.Status);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, result.Outcome.ErrorCode);
        Assert.False(result.Accepted);
        Assert.Empty(presenter.Presented);
    }

    [Fact]
    public async Task Show_rejects_oversized_content()
    {
        var presenter = new FakeToastPresenter();
        var adapter = new WindowsNotificationAdapter(new FakeWindowsPlatformProbe(), presenter);

        var titleTooLong = await adapter.ShowAsync(new NotificationRequest(
            new string('t', WindowsIntegrationContract.MaxNotificationTitleLength + 1),
            "body"));
        var bodyTooLong = await adapter.ShowAsync(new NotificationRequest(
            "title",
            new string('b', WindowsIntegrationContract.MaxNotificationBodyLength + 1)));

        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, titleTooLong.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.InvalidRequest, bodyTooLong.Outcome.ErrorCode);
        Assert.Empty(presenter.Presented);
    }

    [Fact]
    public async Task Show_reports_unsupported_platform_version_and_api()
    {
        var presenter = new FakeToastPresenter();
        var nonWindows = await new WindowsNotificationAdapter(
            new FakeWindowsPlatformProbe { IsWindows = false },
            presenter).ShowAsync(new NotificationRequest("title", "body"));
        var oldVersion = await new WindowsNotificationAdapter(
            new FakeWindowsPlatformProbe
            {
                OsVersion = new Version(10, 0, WindowsIntegrationContract.MinimumSupportedBuild - 1)
            },
            presenter).ShowAsync(new NotificationRequest("title", "body"));
        var missingApi = await new WindowsNotificationAdapter(
            new FakeWindowsPlatformProbe { IsNotificationApiAvailable = false },
            presenter).ShowAsync(new NotificationRequest("title", "body"));

        Assert.Equal(WindowsAdapterStatus.Unsupported, nonWindows.Outcome.Status);
        Assert.Equal(WindowsAdapterErrorCodes.UnsupportedPlatform, nonWindows.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.UnsupportedOsVersion, oldVersion.Outcome.ErrorCode);
        Assert.Equal(WindowsAdapterErrorCodes.ApiUnavailable, missingApi.Outcome.ErrorCode);
        Assert.Empty(presenter.Presented);
    }

    [Fact]
    public async Task Cancelled_request_returns_cancelled_without_presenting()
    {
        var presenter = new FakeToastPresenter();
        var adapter = new WindowsNotificationAdapter(new FakeWindowsPlatformProbe(), presenter);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = await adapter.ShowAsync(new NotificationRequest("title", "body"), cancellation.Token);

        Assert.Equal(WindowsAdapterStatus.Cancelled, result.Outcome.Status);
        Assert.False(result.Accepted);
        Assert.Empty(presenter.Presented);
    }

    [Fact]
    public async Task Presenter_failures_are_mapped_without_leaking_details()
    {
        var adapter = new WindowsNotificationAdapter(
            new FakeWindowsPlatformProbe(),
            new FakeToastPresenter
            {
                OnShow = (_, _) => throw new InvalidOperationException("raw notification secret")
            });

        var result = await adapter.ShowAsync(new NotificationRequest("title", "body"));

        Assert.Equal(WindowsAdapterStatus.Failed, result.Outcome.Status);
        Assert.Equal(WindowsAdapterErrorCodes.NotificationFailed, result.Outcome.ErrorCode);
        Assert.False(result.Accepted);
        Assert.DoesNotContain("secret", result.Outcome.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Toast_xml_escapes_content()
    {
        var xml = WindowsNotificationAdapter.BuildToastXml(
            "A & B <test>",
            "\"quoted\" & <script>");
        var document = XElement.Parse(xml);
        var texts = document
            .Descendants("text")
            .Select(element => element.Value)
            .ToArray();

        Assert.Equal(["A & B <test>", "\"quoted\" & <script>"], texts);
        Assert.DoesNotContain("<script>", xml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Null_request_is_rejected()
    {
        var adapter = new WindowsNotificationAdapter(new FakeWindowsPlatformProbe(), new FakeToastPresenter());
        await Assert.ThrowsAsync<ArgumentNullException>(() => adapter.ShowAsync(null!));
    }
}
