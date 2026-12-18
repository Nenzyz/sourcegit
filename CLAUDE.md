# SourceGit (Nenzyz fork)

Fork of `sourcegit-org/sourcegit` (remote `upstream`); our work lands on `origin` (`Nenzyz/sourcegit`).
Fork-specific feature work is tracked in `docs/superpowers/MASTER_PLAN.md`.

## Agents

| role | agent | model | dispatch |
|---|---|---|---|
| coordinator | claude | (this session) | (this session) |
| planner / modeler | claude | claude-opus-5-5 | task via `/orchestration` |
| implementor | claude | claude-sonnet-5-5 | task via `/orchestration` |
| reviewer | claude | claude-sonnet-5-5 | task via `/orchestration` |
| workhorse | claude | glm-5.3-flash-group | task via `/orchestration` (cheapest model) |
| other | — | — | terminal / manual |

Heavy builds, full test runs and format checks go to the workhorse; implementors run only targeted tests.
