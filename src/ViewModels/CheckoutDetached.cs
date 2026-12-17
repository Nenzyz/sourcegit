using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    public class CheckoutDetached : Popup
    {
        public object Target
        {
            get;
        }

        public bool HasLocalChanges
        {
            get => _repo.LocalChangesCount > 0;
        }

        public Models.DealWithLocalChanges DealWithLocalChanges
        {
            get;
            set;
        }

        public CheckoutDetached(Repository repo, Models.Commit commit)
        {
            _repo = repo;
            _revision = commit.SHA;

            Target = commit;
            DealWithLocalChanges = Preferences.Instance.UseStashAndReapplyByDefault ?
                Models.DealWithLocalChanges.StashAndReapply :
                Models.DealWithLocalChanges.DoNothing;
        }

        public CheckoutDetached(Repository repo, Models.Tag tag)
        {
            _repo = repo;
            _revision = tag.SHA;

            Target = tag;
            DealWithLocalChanges = Preferences.Instance.UseStashAndReapplyByDefault ?
                Models.DealWithLocalChanges.StashAndReapply :
                Models.DealWithLocalChanges.DoNothing;
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            ProgressDescription = $"Checkout Commit '{_revision}' ...";

            var log = _repo.CreateLog("Checkout Commit");
            Use(log);

            if (_repo.CurrentBranch is { IsDetachedHead: true })
            {
                var refs = await new Commands.QueryRefsContainsCommit(_repo.FullPath, _repo.CurrentBranch.Head).GetResultAsync();
                if (refs.Count == 0)
                {
                    var msg = App.Text("Checkout.WarnLostCommits");
                    var shouldContinue = await App.AskConfirmAsync(msg);
                    if (!shouldContinue)
                        return true;
                }
            }

            // Undo: capture BEFORE the git action.
            var undoPrev = await Undo.CheckoutHelper.QueryHeadAsync(_repo.FullPath);
            var undoSnapshot = await Undo.CheckoutAction.CaptureIfDiscardAsync(_repo.FullPath, DealWithLocalChanges);

            var succ = false;
            var needPop = false;

            if (DealWithLocalChanges == Models.DealWithLocalChanges.DoNothing)
            {
                succ = await new Commands.Checkout(_repo.FullPath)
                    .Use(log)
                    .CommitAsync(_revision, false);
            }
            else if (DealWithLocalChanges == Models.DealWithLocalChanges.StashAndReapply)
            {
                var changes = await new Commands.CountLocalChanges(_repo.FullPath, false).GetResultAsync();
                if (changes > 0)
                {
                    succ = await new Commands.Stash(_repo.FullPath)
                        .Use(log)
                        .PushAsync("CHECKOUT_AUTO_STASH", false);
                    if (!succ)
                    {
                        await Undo.CheckoutAction.ReleaseSnapshotAsync(_repo.FullPath, undoSnapshot);
                        log.Complete();
                        _repo.MarkWorkingCopyDirtyManually();
                        return false;
                    }

                    needPop = true;
                }

                succ = await new Commands.Checkout(_repo.FullPath)
                    .Use(log)
                    .CommitAsync(_revision, false);
            }
            else
            {
                succ = await new Commands.Checkout(_repo.FullPath)
                    .Use(log)
                    .CommitAsync(_revision, true);
            }

            if (succ)
            {
                await _repo.AutoUpdateSubmodulesAsync(log);

                if (needPop)
                    await new Commands.Stash(_repo.FullPath)
                        .Use(log)
                        .PopAsync("stash@{0}");

                await Undo.UndoRecorder.RecordCheckoutAsync(_repo, App.Text("Undo.Name.Checkout", _revision.Length > 10 ? _revision[..10] : _revision),
                    undoPrev, _revision, true, DealWithLocalChanges, undoSnapshot);
            }
            else
            {
                await Undo.CheckoutAction.ReleaseSnapshotAsync(_repo.FullPath, undoSnapshot);
            }

            log.Complete();
            return succ;
        }

        private readonly Repository _repo = null;
        private readonly string _revision = string.Empty;
    }
}
