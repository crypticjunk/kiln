// SPDX-License-Identifier: MIT
using Kiln;
using Kiln.FakeUi;
using Xunit;

namespace UiInventoryTestSuite;

[Collection(UiSerial.Name)]
public sealed class EquipmentMoveLifecycleTests : IStorageMirrorLink, IDisposable
{
    private readonly EquipmentSheet _sheet = new(7, 1,
        [new("fixture:slot", "Private label", "Group", new(3), default, 0, 0)],
        [new(new(2), 1, 4, 1), new(new(2), 1, 4, 1)], ItemsStatus.Done);
    private readonly EquipmentMoves.Gate _moves;
    private readonly List<EquipmentPick> _wire = [], _host = [];
    private readonly List<string> _trace = [];
    private EquipmentMoves.Session _session = new(ClientState.Remote, 2, 0, new(121212));
    private long _now = 100;
    private Action? _atSend;

    public EquipmentMoveLifecycleTests()
    {
        PlayerStorageMirror.ResetForTests();
        PlayerStorageMirror.UseLinkForTests(this);
        _moves = new(() => _session, () => _now, (_, sheet, slot, choice) =>
        {
            _host.Add(new(sheet.View, sheet.Seq, slot, choice));
            _atSend?.Invoke();
            return true;
        }, (_, message) => _trace.Add(message));
        PlayerStorageMirror.SheetChanged += _moves.Refresh;
        PlayerStorageMirror.ReceiveSheet(_sheet);
    }

    public void Dispose()
    {
        PlayerStorageMirror.SheetChanged -= _moves.Refresh;
        PlayerStorageMirror.ResetForTests();
    }

    bool IStorageMirrorLink.Hosting => false;
    EntityId IStorageMirrorLink.LocalPlayer => _session.Player;
    IReadOnlyList<StorageMirrorViewer> IStorageMirrorLink.Viewers() => [];
    bool IStorageMirrorLink.CanSend(EntityId player) => false;
    bool IStorageMirrorLink.Send(EntityId player, StorageMirrorUpdate update) => false;
    bool IStorageMirrorLink.SendPick(StorageAmmoPick pick) => false;
    bool IStorageMirrorLink.SendEquipmentPick(EquipmentPick pick)
    {
        _wire.Add(pick);
        _atSend?.Invoke();
        return true;
    }

    private void Host()
    {
        _session = _session with { State = ClientState.Hosting, Server = 11 };
        _moves.Tick(1, 20);
    }

    private bool Pick(EquipmentSheet sheet) => _moves.Submit(sheet, 0, 1, static () => true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosingInsideAuthorityCallDoesNotCancelOrReplayAndRefusalReconcilesWhileClosed(bool hosting)
    {
        if (hosting) Host();
        _atSend = _moves.Cancel;
        Assert.True(Pick(_sheet));
        if (hosting) _moves.Tick(2, 20);
        _now += 120_000;
        _moves.Cancel();
        Assert.True(_moves.Pending(_sheet));
        Assert.False(Pick(_sheet));
        Assert.Equal(new EquipmentPick(7, 1, 0, 1), Assert.Single(_host.Concat(_wire)));
        Assert.Contains("submitted", Assert.Single(_trace));
        PlayerStorageMirror.ReceiveSheet(_sheet with { Result = ItemsStatus.Refused });
        Assert.Single(_trace);
        var fresh = _sheet with { Seq = 2, Result = ItemsStatus.Refused };
        PlayerStorageMirror.ReceiveSheet(fresh);
        Assert.Equal(2, _trace.Count); // no status, draw, tick or reopen needed
        Assert.Contains("#1", _trace[1]);
        Assert.Contains("Refused", _trace[1]);
        Assert.DoesNotContain(_trace, s => s.Contains("121212") || s.Contains("Private label") || s.Contains("fixture:"));
        if (hosting) _moves.Tick(3, 120_000);
        Assert.False(_moves.Pending(_sheet));
        Assert.False(_moves.Pending(fresh));
        Assert.Contains("refused", _moves.Status(fresh).Message);
        Assert.False(Pick(_sheet));
        Assert.Single(_host.Concat(_wire));
    }

    [Theory]
    [InlineData("close")]
    [InlineData("owner")]
    [InlineData("sheet")]
    [InlineData("validation")]
    [InlineData("delay")]
    public void InterruptedDuringFinalHostedCheckRetiresOnlyUnsentIntent(string interruption)
    {
        Host();
        int checks = 0;
        Assert.True(_moves.Submit(_sheet, 0, 1, () =>
        {
            if (++checks == 2)
            {
                switch (interruption)
                {
                    case "close": _moves.Cancel(); break;
                    case "owner": _session = _session with { Player = new(99) }; break;
                    case "sheet": PlayerStorageMirror.ReceiveSheet(_sheet with { Seq = 2 }); break;
                    case "validation": throw new InvalidOperationException();
                    case "delay": _now += EquipmentMoves.Gate.MaxStepMs + 1; break;
                }
            }
            return true;
        }));
        _moves.Tick(2, 20);
        Assert.Equal(2, checks);
        _moves.Tick(3, 20);
        Assert.False(_moves.Pending(_sheet));
        Assert.Empty(_host);
        Assert.Empty(_wire);
        Assert.Empty(_trace);
        if (interruption == "validation") Assert.True(_moves.Status(_sheet).Enabled);
    }

    [Fact]
    public void PauseObservedBetweenStepsDiscardsIntentEvenIfSimulationResumesPromptly()
    {
        Host();
        Assert.True(Pick(_sheet));
        var session = _session;
        _session = default;
        Assert.False(_moves.Status(_sheet).Enabled);
        _session = session;
        _moves.Tick(2, 20);
        Assert.Empty(_host);
        Assert.True(_moves.Status(_sheet).Enabled);
        Assert.True(Pick(_sheet));
        _moves.Tick(3, 20);
        Assert.Single(_host);
    }

    [Fact]
    public void ReplacementCharacterCannotReuseAStillPublishedSheet()
    {
        Assert.True(_moves.Status(_sheet).Enabled);
        _session = _session with { Player = new(99) };
        Assert.False(_moves.Status(_sheet).Enabled);
        Assert.False(Pick(_sheet));
        var delayed = _sheet with { Seq = 2 };
        PlayerStorageMirror.ReceiveSheet(delayed);
        Assert.False(Pick(delayed));
        Assert.Empty(_wire);
        PlayerStorageMirror.WorldStopping();
        var replacement = _sheet with { };
        PlayerStorageMirror.ReceiveSheet(replacement);
        Assert.True(Pick(replacement));
        Assert.Single(_wire);
    }

    [Fact]
    public void UnknownSendOutcomeRemainsBlockedUntilDisconnectAndNeverBecomesSuccess()
    {
        _atSend = () => throw new InvalidOperationException("Private label");
        Assert.False(Pick(_sheet));
        _moves.Cancel();
        Assert.True(_moves.Pending(_sheet));
        Assert.False(Pick(_sheet));
        Assert.Contains("outcome unknown", Assert.Single(_trace));
        Assert.DoesNotContain("Private label", _trace[0]);
        PlayerStorageMirror.WorldStopping();
        Assert.Contains("unconfirmed", _trace[1]);
        Assert.False(_moves.Pending(_sheet));
        PlayerStorageMirror.ReceiveSheet(_sheet with { });
        Assert.False(Pick(_sheet));
        Assert.Single(_wire);
    }

    [Fact]
    public void OlderResponsesAndRegistrationChangesCannotResolveOrRetargetTheNextRequest()
    {
        Assert.True(Pick(_sheet));
        var worn = _sheet with
        {
            Seq = 3,
            Slots = [new("fixture:slot", "Private label", "Group", new(3), new(2), 1, 4)]
        };
        PlayerStorageMirror.ReceiveSheet(worn);
        Assert.True(_moves.Submit(worn, 0, -1, static () => true));
        _moves.Cancel(); // close or switch native tab after the handoff
        _now += 120_000;
        PlayerStorageMirror.ReceiveSheet(worn with { Result = ItemsStatus.NoRoom });
        PlayerStorageMirror.ReceiveSheet(_sheet with { Seq = 2, Result = ItemsStatus.Refused });
        Assert.True(_moves.Pending(worn));
        Assert.False(_moves.Submit(worn, 0, -1, static () => true));

        var retired = worn with { Seq = 4, Slots = [], Pack = [], Result = ItemsStatus.Dropped };
        PlayerStorageMirror.ReceiveSheet(retired);
        Assert.False(_moves.Pending(worn));
        Assert.False(_moves.Status(retired).Enabled);
        var replacement = _sheet with
        {
            Seq = 5,
            Slots = [new("other:slot", "Private label", "Group", new(3), default, 0, 0)]
        };
        PlayerStorageMirror.ReceiveSheet(replacement);
        PlayerStorageMirror.ReceiveSheet(worn);
        Assert.False(Pick(_sheet));
        Assert.False(_moves.Submit(worn, 0, -1, static () => true));
        Assert.True(_moves.Status(replacement).Enabled);
        Assert.Equal([new EquipmentPick(7, 1, 0, 1), new EquipmentPick(7, 3, 0, -1)], _wire.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WorldExitWhileWaitingRequiresNewSelectionEvenWhenTheNextViewReusesAllIndices(bool hosting)
    {
        if (hosting) Host();
        Assert.True(Pick(_sheet));
        if (hosting) _moves.Tick(2, 20);
        Assert.True(_moves.Pending(_sheet));
        _moves.Cancel();
        PlayerStorageMirror.WorldStopping();
        _session = _session with { World = 3 };
        var restored = _sheet with { View = 42 };
        PlayerStorageMirror.ReceiveSheet(restored);
        if (hosting) _moves.Tick(1, 20);
        Assert.True(_moves.Status(restored).Enabled);
        Assert.False(Pick(_sheet));
        Assert.Single(_wire.Concat(_host));
        Assert.True(_moves.Submit(restored, 0, 0, static () => true));
        if (hosting) _moves.Tick(2, 20);
        Assert.Equal([new EquipmentPick(7, 1, 0, 1), new EquipmentPick(42, 1, 0, 0)], _wire.Concat(_host).ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrelatedRefreshNeverConfirmsAPickByLabelIndexOrAppearance(bool hosting)
    {
        if (hosting) Host();
        Assert.True(Pick(_sheet));
        if (hosting) _moves.Tick(2, 20);
        var wrongSlot = new ExtraEquipmentSlotView("second:slot", "Private label", "Group", new(3), new(2), 1, 4);
        var other = _sheet with { Seq = 2, Slots = [wrongSlot, _sheet.Slots[0]] };
        PlayerStorageMirror.ReceiveSheet(other);
        Assert.True(_moves.Pending(other));
        _moves.Cancel(); // returning from a different page does not release the pending operation
        Assert.Contains("Rejoin", _moves.Status(other).Message);
        Assert.False(_moves.Submit(other, 0, -1, static () => true));
        Assert.False(_moves.Submit(other, 1, 0, static () => true));
        var wrongLevel = new ExtraEquipmentSlotView("fixture:slot", "Private label", "Group", new(3), new(2), 1, 9);
        var mismatch = other with { Seq = 3, Slots = [wrongSlot, wrongLevel] };
        PlayerStorageMirror.ReceiveSheet(mismatch);
        Assert.True(_moves.Pending(mismatch));
        PlayerStorageMirror.ReceiveSheet(other with { Result = ItemsStatus.Refused });
        Assert.False(_moves.Status(mismatch).Enabled);
        Assert.Single(_wire.Concat(_host));
        var exact = new ExtraEquipmentSlotView("fixture:slot", "Renamed", "Group", new(3), new(2), 1, 4);
        var settled = mismatch with { Seq = 4, Slots = [wrongSlot, exact] };
        PlayerStorageMirror.ReceiveSheet(settled);
        Assert.Equal((true, ""), _moves.Status(settled));
        Assert.True(_moves.Submit(settled, 1, -1, static () => true));
        if (hosting) _moves.Tick(3, 20);
        Assert.Equal(2, _wire.Concat(_host).Count());
        var missing = settled with { Seq = 5, Slots = [wrongSlot] };
        PlayerStorageMirror.ReceiveSheet(missing);
        Assert.True(_moves.Pending(missing)); // a missing registration is not an empty slot
        Assert.False(_moves.Submit(missing, 0, -1, static () => true));
        var returned = _sheet with { Seq = 6, Pack = [.. _sheet.Pack, new(new(2), 1, 4, 1)] };
        PlayerStorageMirror.ReceiveSheet(returned);
        Assert.Equal((true, ""), _moves.Status(returned));
        Assert.Equal(2, _wire.Concat(_host).Count());
        Assert.DoesNotContain(_trace, s => s.Contains("success", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LongSilenceOffersRecoveryButNeverRetriesOrUnlocksAButton()
    {
        Assert.True(Pick(_sheet));
        Assert.Contains("Waiting", _moves.Status(_sheet).Message);
        _now += 60_000;
        Assert.Contains("Rejoin", _moves.Status(_sheet).Message);
        _moves.Cancel();
        for (int i = 0; i < 256; ++i)
        {
            _now += 1000;
            Assert.False(_moves.Status(_sheet).Enabled);
            Assert.False(Pick(_sheet));
        }
        Assert.Single(_wire);
        PlayerStorageMirror.WorldStopping();
        _session = _session with { World = 37 };
        var rejoined = _sheet with { View = 108 };
        PlayerStorageMirror.ReceiveSheet(rejoined);
        Assert.True(_moves.Status(rejoined).Enabled);
        Assert.Single(_wire);
        Assert.True(Pick(rejoined));
        Assert.Equal(2, _wire.Count);
    }

    [Theory]
    [InlineData(ItemsStatus.NoInventory)]
    [InlineData(ItemsStatus.Unavailable)]
    public void UnavailableStorageRequiresANewPublicationBeforeInput(ItemsStatus refusal)
    {
        Assert.True(Pick(_sheet));
        var denied = _sheet with { Seq = 2, Result = refusal };
        PlayerStorageMirror.ReceiveSheet(denied);
        Assert.False(Pick(denied));
        Assert.False(_moves.Status(denied).Enabled);
        Assert.Contains("Storage unavailable", _moves.Status(denied).Message);
        Assert.Single(_wire);
        var ready = _sheet with { Seq = 3 };
        PlayerStorageMirror.ReceiveSheet(ready);
        Assert.True(_moves.Status(ready).Enabled);
        Assert.Single(_wire);
        Assert.True(Pick(ready));
        Assert.Equal(2, _wire.Count);
    }

    [Fact]
    public void RepeatedVisitsAndSameLookingRevisionsRequireFreshExplicitSelection()
    {
        var sheet = _sheet;
        for (int i = 0; i < 512; ++i)
        {
            int choice = i % 2;
            Assert.True(_moves.Submit(sheet, 0, choice, static () => true));
            _moves.Cancel();
            Assert.False(Pick(sheet));
            Assert.Equal(new EquipmentPick(7, sheet.Seq, 0, choice), _wire[i]);
            var unrelated = sheet with { Seq = sheet.Seq + 1, Result = ItemsStatus.Done };
            PlayerStorageMirror.ReceiveSheet(unrelated);
            PlayerStorageMirror.ReceiveSheet(sheet);
            Assert.False(Pick(sheet));
            Assert.False(Pick(unrelated));
            Assert.False(_moves.Status(unrelated).Enabled);
            var next = sheet with { Seq = sheet.Seq + 2, Result = ItemsStatus.Refused };
            PlayerStorageMirror.ReceiveSheet(next);
            Assert.True(_moves.Status(next).Enabled);
            Assert.Contains("refused", _moves.Status(next).Message);
            sheet = next;
        }
        Assert.Equal(512, _wire.Count);
        Assert.Equal(1024, _trace.Count);
        Assert.DoesNotContain(_trace, s => s.Contains("success", StringComparison.OrdinalIgnoreCase));
    }
}
