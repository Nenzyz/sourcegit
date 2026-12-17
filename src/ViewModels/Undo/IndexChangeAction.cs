using System.Threading.Tasks;

namespace SourceGit.ViewModels.Undo
{
    public class IndexChangeAction : Models.UndoableAction
    {
        public override string Name => _name;

        public IndexChangeAction(string name, string beforeTree, string afterTree)
        {
            _name = name;
            _before = beforeTree;
            _after = afterTree;
        }

        /// <summary>
        ///     Snapshot the index as a tree. Returns null when it cannot be written
        ///     (unmerged entries during a conflict).
        /// </summary>
        public static Task<string> CaptureAsync(string repo)
        {
            return new Commands.WriteTree(repo) { RaiseError = false }.GetResultAsync();
        }

        /// <summary>
        ///     Build the action from two captures. Returns null when either capture failed:
        ///     the stage/unstage itself must still run, but it is not recorded (cannot be undone).
        /// </summary>
        public static IndexChangeAction TryCreate(string name, string beforeTree, string afterTree)
        {
            if (string.IsNullOrEmpty(beforeTree) || string.IsNullOrEmpty(afterTree))
                return null;
            return new IndexChangeAction(name, beforeTree, afterTree);
        }

        public override async Task<bool> UndoAsync(Models.IUndoContext ctx)
        {
            return await new Commands.ReadTree(ctx.RepoPath, _before).Use(ctx.Log).ExecAsync();
        }

        public override async Task<bool> RedoAsync(Models.IUndoContext ctx)
        {
            return await new Commands.ReadTree(ctx.RepoPath, _after).Use(ctx.Log).ExecAsync();
        }

        private readonly string _name;
        private readonly string _before;
        private readonly string _after;
    }
}
