namespace TimeGuard.Core.Tests;

public class ExtraTimeRequestRulesTests
{
    private const string ChildSid = "S-1-5-21-1000-2000-3000-1001";
    private const string ParentSid = "S-1-5-21-1000-2000-3000-500";
    private static readonly DateTimeOffset T0 = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    private static ExtraTimeRequest NewRequest(
        string id = "req-1",
        string sid = ChildSid,
        int minutes = 15,
        DateTimeOffset? now = null) =>
        ExtraTimeRequestRules.Create(id, sid, minutes, now ?? T0);

    [Fact]
    public void Create_builds_pending_request_with_default_ttl_and_utc_timestamps()
    {
        var localNow = new DateTimeOffset(2026, 12, 28, 13, 30, 0, TimeSpan.FromHours(3));

        var request = ExtraTimeRequestRules.Create("req-42", ChildSid, 30, localNow);

        Assert.Equal("req-42", request.Id);
        Assert.Equal(ChildSid, request.RequesterSid);
        Assert.Equal(30, request.Minutes);
        Assert.Equal(ExtraTimeRequestStatus.Pending, request.Status);
        Assert.Equal(new DateTimeOffset(2026, 12, 28, 10, 30, 0, TimeSpan.Zero), request.CreatedAtUtc);
        Assert.Equal(new DateTimeOffset(2026, 12, 28, 10, 40, 0, TimeSpan.Zero), request.ExpiresAtUtc);
        Assert.Equal(TimeSpan.FromMinutes(10), request.ExpiresAtUtc - request.CreatedAtUtc);
        Assert.Null(request.DecidedAtUtc);
        request.Validate();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(1440)]
    public void Create_accepts_minutes_within_allowed_range(int minutes)
    {
        var request = ExtraTimeRequestRules.Create("req-1", ChildSid, minutes, T0);

        Assert.Equal(minutes, request.Minutes);
        Assert.True(ExtraTimeRequestRules.IsValidMinutes(minutes));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1441)]
    public void Create_rejects_minutes_outside_allowed_range(int minutes)
    {
        Assert.False(ExtraTimeRequestRules.IsValidMinutes(minutes));
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            ExtraTimeRequestRules.Create("req-1", ChildSid, minutes, T0));
        Assert.Equal("minutes", exception.ParamName);
        Assert.Throws<ArgumentOutOfRangeException>(() => ExtraTimeRequestRules.ValidateMinutes(minutes));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_rejects_empty_identifier(string id)
    {
        Assert.Throws<ArgumentException>(() => ExtraTimeRequestRules.Create(id, ChildSid, 15, T0));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_rejects_empty_requester_sid(string sid)
    {
        Assert.Throws<ArgumentException>(() => ExtraTimeRequestRules.Create("req-1", sid, 15, T0));
    }

    [Fact]
    public void Validate_rejects_inconsistent_request_fields()
    {
        var missingId = NewRequest();
        missingId.Id = " ";
        Assert.Throws<InvalidDataException>(() => missingId.Validate());

        var missingSid = NewRequest();
        missingSid.RequesterSid = string.Empty;
        Assert.Throws<InvalidDataException>(() => missingSid.Validate());

        var invalidMinutes = NewRequest();
        invalidMinutes.Minutes = 1441;
        Assert.Throws<InvalidDataException>(() => invalidMinutes.Validate());

        var undefinedStatus = NewRequest();
        undefinedStatus.Status = (ExtraTimeRequestStatus)99;
        Assert.Throws<InvalidDataException>(() => undefinedStatus.Validate());

        var noCreatedAt = NewRequest();
        noCreatedAt.CreatedAtUtc = default;
        Assert.Throws<InvalidDataException>(() => noCreatedAt.Validate());

        var expiryNotAfterCreation = NewRequest();
        expiryNotAfterCreation.ExpiresAtUtc = expiryNotAfterCreation.CreatedAtUtc;
        Assert.Throws<InvalidDataException>(() => expiryNotAfterCreation.Validate());

        var pendingWithDecision = NewRequest();
        pendingWithDecision.DecidedAtUtc = T0;
        Assert.Throws<InvalidDataException>(() => pendingWithDecision.Validate());

        var terminalWithoutDecision = NewRequest();
        terminalWithoutDecision.Status = ExtraTimeRequestStatus.Approved;
        Assert.Throws<InvalidDataException>(() => terminalWithoutDecision.Validate());
    }

    [Fact]
    public void Clone_copies_all_fields_without_sharing_state()
    {
        var request = NewRequest(minutes: 45);
        ExtraTimeRequestRules.Transition(request, ExtraTimeRequestStatus.Approved, T0.AddMinutes(2));

        var clone = request.Clone();
        Assert.Equal(request.Id, clone.Id);
        Assert.Equal(request.RequesterSid, clone.RequesterSid);
        Assert.Equal(request.Minutes, clone.Minutes);
        Assert.Equal(request.Status, clone.Status);
        Assert.Equal(request.CreatedAtUtc, clone.CreatedAtUtc);
        Assert.Equal(request.ExpiresAtUtc, clone.ExpiresAtUtc);
        Assert.Equal(request.DecidedAtUtc, clone.DecidedAtUtc);

        clone.Status = ExtraTimeRequestStatus.Pending;
        clone.DecidedAtUtc = null;
        Assert.Equal(ExtraTimeRequestStatus.Approved, request.Status);
        Assert.NotNull(request.DecidedAtUtc);
    }

    [Theory]
    [InlineData(ExtraTimeRequestStatus.Approved)]
    [InlineData(ExtraTimeRequestStatus.Denied)]
    [InlineData(ExtraTimeRequestStatus.Expired)]
    [InlineData(ExtraTimeRequestStatus.Cancelled)]
    public void Pending_request_can_transition_to_any_terminal_status(ExtraTimeRequestStatus next)
    {
        var request = NewRequest();
        var decidedAt = T0.AddMinutes(1).AddSeconds(20);

        Assert.True(ExtraTimeRequestRules.CanTransition(ExtraTimeRequestStatus.Pending, next));

        ExtraTimeRequestRules.Transition(request, next, decidedAt);

        Assert.Equal(next, request.Status);
        Assert.Equal(decidedAt, request.DecidedAtUtc);
        request.Validate();
    }

    [Fact]
    public void Transition_from_any_terminal_status_is_rejected()
    {
        var terminalStatuses = new[]
        {
            ExtraTimeRequestStatus.Approved,
            ExtraTimeRequestStatus.Denied,
            ExtraTimeRequestStatus.Expired,
            ExtraTimeRequestStatus.Cancelled,
        };
        var targetStatuses = new[]
        {
            ExtraTimeRequestStatus.Pending,
            ExtraTimeRequestStatus.Approved,
            ExtraTimeRequestStatus.Denied,
            ExtraTimeRequestStatus.Expired,
            ExtraTimeRequestStatus.Cancelled,
        };

        Assert.False(ExtraTimeRequestRules.CanTransition(
            ExtraTimeRequestStatus.Pending, ExtraTimeRequestStatus.Pending));

        foreach (var from in terminalStatuses)
        {
            var request = NewRequest();
            ExtraTimeRequestRules.Transition(request, from, T0.AddMinutes(1));
            var initialDecidedAt = request.DecidedAtUtc;

            foreach (var to in targetStatuses)
            {
                Assert.False(ExtraTimeRequestRules.CanTransition(from, to));
                Assert.Throws<InvalidOperationException>(() =>
                    ExtraTimeRequestRules.Transition(request, to, T0.AddMinutes(2)));
            }

            Assert.Equal(from, request.Status);
            Assert.Equal(initialDecidedAt, request.DecidedAtUtc);
        }
    }

    [Fact]
    public void Transition_rejects_undefined_target_status()
    {
        var request = NewRequest();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ExtraTimeRequestRules.Transition(request, (ExtraTimeRequestStatus)99, T0.AddMinutes(1)));
        Assert.Equal(ExtraTimeRequestStatus.Pending, request.Status);
        Assert.Null(request.DecidedAtUtc);
    }

    [Fact]
    public void Active_state_and_effective_status_respect_expiry_boundary()
    {
        var request = NewRequest();

        Assert.True(ExtraTimeRequestRules.IsActive(request, T0));
        Assert.True(ExtraTimeRequestRules.IsActive(
            request, request.ExpiresAtUtc - TimeSpan.FromTicks(1)));
        Assert.Equal(
            ExtraTimeRequestStatus.Pending,
            ExtraTimeRequestRules.GetEffectiveStatus(
                request, request.ExpiresAtUtc - TimeSpan.FromTicks(1)));

        Assert.False(ExtraTimeRequestRules.IsActive(request, request.ExpiresAtUtc));
        Assert.Equal(
            ExtraTimeRequestStatus.Expired,
            ExtraTimeRequestRules.GetEffectiveStatus(request, request.ExpiresAtUtc));
        Assert.False(ExtraTimeRequestRules.IsActive(request, request.ExpiresAtUtc.AddMinutes(1)));

        // Проверка эффективного статуса не мутирует заявку.
        Assert.Equal(ExtraTimeRequestStatus.Pending, request.Status);
        Assert.Null(request.DecidedAtUtc);
    }

    [Fact]
    public void Effective_status_keeps_terminal_statuses_regardless_of_expiry()
    {
        var request = NewRequest();
        ExtraTimeRequestRules.Transition(request, ExtraTimeRequestStatus.Denied, T0.AddMinutes(1));

        Assert.Equal(
            ExtraTimeRequestStatus.Denied,
            ExtraTimeRequestRules.GetEffectiveStatus(request, request.ExpiresAtUtc.AddDays(1)));
        Assert.False(ExtraTimeRequestRules.IsActive(request, request.ExpiresAtUtc.AddDays(1)));
    }

    [Fact]
    public void ExpireIfNeeded_transitions_pending_request_once_at_boundary()
    {
        var request = NewRequest();

        Assert.False(ExtraTimeRequestRules.ExpireIfNeeded(
            request, request.ExpiresAtUtc - TimeSpan.FromTicks(1)));
        Assert.Equal(ExtraTimeRequestStatus.Pending, request.Status);

        Assert.True(ExtraTimeRequestRules.ExpireIfNeeded(request, request.ExpiresAtUtc));
        Assert.Equal(ExtraTimeRequestStatus.Expired, request.Status);
        Assert.Equal(request.ExpiresAtUtc, request.DecidedAtUtc);
        request.Validate();

        var decodedAt = request.DecidedAtUtc;
        Assert.False(ExtraTimeRequestRules.ExpireIfNeeded(request, request.ExpiresAtUtc.AddMinutes(5)));
        Assert.Equal(decodedAt, request.DecidedAtUtc);
    }

    [Fact]
    public void ExpireIfNeeded_does_not_change_completed_request()
    {
        var request = NewRequest();
        ExtraTimeRequestRules.Transition(request, ExtraTimeRequestStatus.Approved, T0.AddMinutes(1));

        Assert.False(ExtraTimeRequestRules.ExpireIfNeeded(request, request.ExpiresAtUtc.AddHours(1)));
        Assert.Equal(ExtraTimeRequestStatus.Approved, request.Status);
        Assert.Equal(T0.AddMinutes(1), request.DecidedAtUtc);
    }

    [Fact]
    public void CheckCreation_allows_request_without_active_or_recent_requests()
    {
        Assert.Equal(
            ExtraTimeRequestCreationDecision.Allowed,
            ExtraTimeRequestRules.CheckCreation([], ChildSid, T0));

        var otherUserActive = NewRequest(id: "other", sid: ParentSid, now: T0.AddMinutes(-1));
        Assert.Equal(
            ExtraTimeRequestCreationDecision.Allowed,
            ExtraTimeRequestRules.CheckCreation([otherUserActive], ChildSid, T0));
    }

    [Fact]
    public void CheckCreation_rejects_second_active_request_for_same_user()
    {
        var active = NewRequest(now: T0.AddMinutes(-1));

        Assert.Equal(
            ExtraTimeRequestCreationDecision.ActiveRequestExists,
            ExtraTimeRequestRules.CheckCreation([active], ChildSid, T0));

        // Заявка с истёкшим сроком не считается активной.
        var expired = NewRequest(now: T0.AddMinutes(-11));
        Assert.Equal(
            ExtraTimeRequestCreationDecision.Allowed,
            ExtraTimeRequestRules.CheckCreation([expired], ChildSid, T0));
    }

    [Fact]
    public void CheckCreation_enforces_hourly_limit_across_all_statuses()
    {
        var approved = NewRequest(id: "approved", now: T0.AddMinutes(-40));
        ExtraTimeRequestRules.Transition(approved, ExtraTimeRequestStatus.Approved, T0.AddMinutes(-39));
        var denied = NewRequest(id: "denied", now: T0.AddMinutes(-30));
        ExtraTimeRequestRules.Transition(denied, ExtraTimeRequestStatus.Denied, T0.AddMinutes(-29));
        var cancelled = NewRequest(id: "cancelled", now: T0.AddMinutes(-20));
        ExtraTimeRequestRules.Transition(cancelled, ExtraTimeRequestStatus.Cancelled, T0.AddMinutes(-19));

        Assert.Equal(
            ExtraTimeRequestCreationDecision.HourlyLimitExceeded,
            ExtraTimeRequestRules.CheckCreation([approved, denied, cancelled], ChildSid, T0));

        // Другой пользователь не страдает от лимита первого.
        Assert.Equal(
            ExtraTimeRequestCreationDecision.Allowed,
            ExtraTimeRequestRules.CheckCreation([approved, denied, cancelled], ParentSid, T0));

        // Заявка старше окна не учитывается: на границе ровно час уже не считается.
        var onBoundary = NewRequest(id: "old", now: T0 - TimeSpan.FromHours(1));
        Assert.Equal(
            ExtraTimeRequestCreationDecision.Allowed,
            ExtraTimeRequestRules.CheckCreation(
                [onBoundary, approved, denied], ChildSid, T0));
    }

    [Fact]
    public void CheckCreation_counts_requests_with_future_timestamp_after_clock_rollback()
    {
        var future = NewRequest(id: "future", now: T0.AddMinutes(30));
        ExtraTimeRequestRules.Transition(future, ExtraTimeRequestStatus.Approved, T0.AddMinutes(31));

        Assert.Equal(1, ExtraTimeRequestRules.CountRequestsInRateWindow([future], ChildSid, T0));

        var recent1 = NewRequest(id: "r1", now: T0.AddMinutes(-20));
        var recent2 = NewRequest(id: "r2", now: T0.AddMinutes(-10));
        Assert.Equal(
            ExtraTimeRequestCreationDecision.HourlyLimitExceeded,
            ExtraTimeRequestRules.CheckCreation([future, recent1, recent2], ChildSid, T0));
    }

    [Fact]
    public void CountRequestsInRateWindow_filters_by_requester_and_window()
    {
        var mineOld = NewRequest(id: "mine-old", sid: ChildSid, now: T0.AddHours(-2));
        var mineRecent = NewRequest(id: "mine-recent", sid: ChildSid, now: T0.AddMinutes(-59));
        var otherRecent = NewRequest(id: "other-recent", sid: ParentSid, now: T0.AddMinutes(-1));

        Assert.Equal(
            1,
            ExtraTimeRequestRules.CountRequestsInRateWindow([mineOld, mineRecent, otherRecent], ChildSid, T0));

        Assert.Throws<ArgumentNullException>(() =>
            ExtraTimeRequestRules.CountRequestsInRateWindow(null!, ChildSid, T0));
        Assert.Throws<ArgumentException>(() =>
            ExtraTimeRequestRules.CountRequestsInRateWindow([], " ", T0));
    }

    [Fact]
    public void Create_and_creation_check_support_custom_ttl_and_rate_limit()
    {
        var request = ExtraTimeRequestRules.Create(
            "req-custom",
            ChildSid,
            20,
            T0,
            TimeSpan.FromSeconds(45));

        Assert.Equal(T0.AddSeconds(45), request.ExpiresAtUtc);
        Assert.True(ExtraTimeRequestRules.IsActive(request, T0.AddSeconds(44)));
        Assert.False(ExtraTimeRequestRules.IsActive(request, T0.AddSeconds(45)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ExtraTimeRequestRules.Create("req-bad", ChildSid, 15, T0, TimeSpan.Zero));

        var first = NewRequest(id: "r1", now: T0.AddMinutes(-90));
        var second = NewRequest(id: "r2", now: T0.AddMinutes(-80));
        Assert.Equal(
            ExtraTimeRequestCreationDecision.HourlyLimitExceeded,
            ExtraTimeRequestRules.CheckCreation(
                [first, second],
                ChildSid,
                T0,
                maxRequestsPerHour: 2,
                rateLimitWindow: TimeSpan.FromHours(2)));
        Assert.Equal(
            ExtraTimeRequestCreationDecision.Allowed,
            ExtraTimeRequestRules.CheckCreation(
                [first, second],
                ChildSid,
                T0,
                maxRequestsPerHour: 2,
                rateLimitWindow: TimeSpan.FromHours(1)));
        Assert.Equal(
            2,
            ExtraTimeRequestRules.CountRequestsInRateWindow(
                [first, second],
                ChildSid,
                T0,
                TimeSpan.FromHours(2)));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ExtraTimeRequestRules.CheckCreation([], ChildSid, T0, maxRequestsPerHour: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ExtraTimeRequestRules.CheckCreation([], ChildSid, T0, rateLimitWindow: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ExtraTimeRequestRules.CountRequestsInRateWindow([], ChildSid, T0, TimeSpan.Zero));
    }

    [Fact]
    public void Creation_checks_reject_null_collection_or_entry()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ExtraTimeRequestRules.CheckCreation(null!, ChildSid, T0));
        Assert.Throws<ArgumentException>(() =>
            ExtraTimeRequestRules.CheckCreation(new ExtraTimeRequest[] { null! }, ChildSid, T0));
        Assert.Throws<ArgumentException>(() =>
            ExtraTimeRequestRules.CheckCreation([], " ", T0));
    }
}
