using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SourceGit.Models;
using SourceGit.ViewModels;
using Xunit;

namespace SourceGit.Tests.ViewModels
{
    public class UndoStackTests
    {
        private class FakeAction : UndoableAction
        {
            public FakeAction(string name) { _name = name; }
            public override string Name => _name;
            public bool FailUndo, FailRedo, ThrowOnRelease;
            public int Undos, Redos, Releases;
            public override Task<bool> UndoAsync(IUndoContext ctx) { Undos++; return Task.FromResult(!FailUndo); }
            public override Task<bool> RedoAsync(IUndoContext ctx) { Redos++; return Task.FromResult(!FailRedo); }
            public override Task ReleaseAsync(string repoPath)
            {
                Releases++;
                return ThrowOnRelease ? throw new System.InvalidOperationException("release") : Task.CompletedTask;
            }
            private readonly string _name;
        }

        private readonly List<(string Msg, bool IsError)> _notes = new();
        private UndoStack NewStack() => new UndoStack("/repo", _ => new TestUndoContext("/repo"), (m, e) => _notes.Add((m, e)));

        [Fact]
        public async Task UndoThenRedoMovesEntry()
        {
            var s = NewStack();
            var a = new FakeAction("A");
            s.Record(a);
            Assert.True(s.CanUndo);
            Assert.Equal("A", s.UndoName);

            Assert.True(await s.UndoAsync());
            Assert.Equal(1, a.Undos);
            Assert.False(s.CanUndo);
            Assert.True(s.CanRedo);
            Assert.Equal("A", s.RedoName);

            Assert.True(await s.RedoAsync());
            Assert.Equal(1, a.Redos);
            Assert.True(s.CanUndo);
            Assert.False(s.CanRedo);
            Assert.All(_notes, n => Assert.False(n.IsError));
        }

        [Fact]
        public void CapacityDropsOldestAndReleasesIt()
        {
            var s = NewStack();
            var actions = new List<FakeAction>();
            for (var i = 0; i < UndoStack.Capacity + 1; i++)
            {
                var a = new FakeAction($"A{i}");
                actions.Add(a);
                s.Record(a);
            }

            Assert.Equal(1, actions[0].Releases);
            Assert.Equal($"A{UndoStack.Capacity}", s.UndoName);
            Assert.All(actions.Skip(1), a => Assert.Equal(0, a.Releases));
        }

        [Fact]
        public async Task HistoryDepthIsThirtyLikeTower()
        {
            Assert.Equal(30, UndoStack.Capacity);

            var s = NewStack();
            var actions = new List<FakeAction>();
            for (var i = 0; i < 31; i++)
            {
                var a = new FakeAction($"A{i}");
                actions.Add(a);
                s.Record(a);
            }

            Assert.Equal(1, actions[0].Releases);
            var undone = 0;
            while (s.CanUndo && await s.UndoAsync())
                undone++;
            Assert.Equal(30, undone);
            Assert.Equal("A1", s.RedoName);
        }

        [Fact]
        public async Task RecordClearsAndReleasesRedo()
        {
            var s = NewStack();
            var a = new FakeAction("A");
            s.Record(a);
            await s.UndoAsync();
            s.Record(new FakeAction("B"));

            Assert.False(s.CanRedo);
            Assert.Equal(1, a.Releases);
        }

        [Fact]
        public async Task FailedUndoDropsEntryAndNotifiesError()
        {
            var s = NewStack();
            var a = new FakeAction("A") { FailUndo = true };
            s.Record(a);

            Assert.False(await s.UndoAsync());
            Assert.False(s.CanUndo);
            Assert.False(s.CanRedo);
            Assert.Equal(0, a.Releases); // refs stay pinned until repo-open/close cleanup
            Assert.Contains(_notes, n => n.IsError);
        }

        [Fact]
        public async Task FailedRedoDropsEntry()
        {
            var s = NewStack();
            var a = new FakeAction("A") { FailRedo = true };
            s.Record(a);
            await s.UndoAsync();

            Assert.False(await s.RedoAsync());
            Assert.False(s.CanRedo);
            Assert.False(s.CanUndo);
            Assert.Equal(0, a.Releases);
        }

        [Fact]
        public async Task EmptyStackIsNoOp()
        {
            var s = NewStack();
            Assert.False(await s.UndoAsync());
            Assert.False(await s.RedoAsync());
            Assert.Empty(_notes);
        }

        [Fact]
        public void ClearReleasesEverything()
        {
            var s = NewStack();
            var a = new FakeAction("A");
            var b = new FakeAction("B");
            s.Record(a);
            s.Record(b);
            s.Clear();

            Assert.False(s.CanUndo);
            Assert.Equal(1, a.Releases);
            Assert.Equal(1, b.Releases);
        }

        [Fact]
        public async Task ExceptionInUndoCountsAsFailure()
        {
            var s = new UndoStack("/repo", _ => new TestUndoContext("/repo"), (m, e) => _notes.Add((m, e)));
            s.Record(new ThrowingAction());
            Assert.False(await s.UndoAsync());
            Assert.False(s.CanUndo);
        }

        [Fact]
        public async Task ThrowingBeginRunDoesNotLeakOrWedgeTheStack()
        {
            var calls = 0;
            var s = new UndoStack("/repo", _ =>
            {
                if (calls++ == 0)
                    throw new System.InvalidOperationException("no context");
                return new TestUndoContext("/repo");
            }, (m, e) => _notes.Add((m, e)));
            var a = new FakeAction("A");
            s.Record(a);

            Assert.False(await s.UndoAsync());
            Assert.False(s.IsBusy);
            Assert.True(s.CanUndo); // nothing ran: the entry is still undoable
            Assert.Equal(0, a.Undos);
            Assert.Equal(0, a.Releases);
            Assert.Contains(_notes, n => n.IsError);

            Assert.True(await s.UndoAsync());
            Assert.Equal(1, a.Undos);
            Assert.True(s.CanRedo);
        }

        [Fact]
        public async Task ThrowingNotifyDoesNotWedgeTheStack()
        {
            var s = new UndoStack("/repo", _ => new TestUndoContext("/repo"), (m, e) => throw new System.InvalidOperationException("notify"));
            var a = new FakeAction("A");
            s.Record(a);

            Assert.True(await s.UndoAsync());
            Assert.False(s.IsBusy);
            Assert.False(s.CanUndo);
            Assert.True(s.CanRedo);

            Assert.True(await s.RedoAsync());
            Assert.True(s.CanUndo);
            Assert.False(s.IsBusy);
        }

        [Fact]
        public async Task RecordWhileBusyIsDiscardedAndReleased()
        {
            var s = NewStack();
            var late = new FakeAction("late");
            var a = new RecordingAction(() => s.Record(late));
            s.Record(a);

            Assert.True(await s.UndoAsync());
            Assert.Equal(1, late.Releases);
            Assert.True(s.CanRedo);
            Assert.False(s.CanUndo);
        }

        [Fact]
        public async Task UndoingEverythingKeepsAllRedoable()
        {
            var s = NewStack();
            var actions = new List<FakeAction>();
            for (var i = 0; i < UndoStack.Capacity; i++)
            {
                var a = new FakeAction($"A{i}");
                actions.Add(a);
                s.Record(a);
            }

            for (var i = 0; i < UndoStack.Capacity; i++)
                Assert.True(await s.UndoAsync());
            Assert.Equal("A0", s.RedoName);
            Assert.All(actions, a => Assert.Equal(0, a.Releases));

            for (var i = 0; i < UndoStack.Capacity; i++)
                Assert.True(await s.RedoAsync());
            Assert.Equal($"A{UndoStack.Capacity - 1}", s.UndoName);
        }

        [Fact]
        public async Task ReleaseExceptionsAreObservedNotThrown()
        {
            var s = NewStack();
            var bad = new FakeAction("bad") { ThrowOnRelease = true };
            s.Record(bad);
            for (var i = 0; i < UndoStack.Capacity; i++)
                s.Record(new FakeAction($"A{i}"));

            await s.WaitForReleasesAsync(); // must not throw
            Assert.Equal(1, bad.Releases);
        }

        private class RecordingAction : UndoableAction
        {
            public RecordingAction(System.Action onUndo) { _onUndo = onUndo; }
            public override string Name => "R";
            public override Task<bool> UndoAsync(IUndoContext ctx) { _onUndo(); return Task.FromResult(true); }
            public override Task<bool> RedoAsync(IUndoContext ctx) => Task.FromResult(true);
            private readonly System.Action _onUndo;
        }

        private class ThrowingAction : UndoableAction
        {
            public override string Name => "T";
            public override Task<bool> UndoAsync(IUndoContext ctx) => throw new System.InvalidOperationException("boom");
            public override Task<bool> RedoAsync(IUndoContext ctx) => Task.FromResult(true);
        }
    }
}
