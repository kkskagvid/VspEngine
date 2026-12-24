namespace AutoTest.Cli;

internal static class HelpText
{
    public const string Version = "1.0.0";

    public const string General = """
AutoTest 1.0.0 - external, TOML-configured automated test runner

USAGE
  autotest <command> [config.toml] [options]

COMMANDS
  run       Select and execute cases, write artifacts and reports
  list      Show declared (or selected) stages, cases and steps
  validate  Parse the plan, load plugins and verify registered kinds/reporters
  help      Show this help (optionally: help run)
  version   Print the version

COMMON OPTIONS
  -c, --config <path>    Plan file (default: ./autotest.toml)
  -s, --stage <id>       Run only this stage; repeat to choose several. Explicitly naming
                         a disabled stage opts it in. Without --stage only enabled stages run.
      --all              Select every declared stage, including disabled ones
      --skip-stage <id>  Remove a stage; repeatable
      --case <glob>      Run matching case ids (or STAGE/CASE); repeatable. Explicitly naming
                         a disabled case opts it in.
      --exclude <glob>   Exclude matching case ids/stage-qualified ids; repeatable
      --tag <tag>        Require a case tag; repeatable (all required tags must be present)
      --skip-tag <tag>   Exclude cases carrying this tag; repeatable
  -D, --set <K=V>        Override a plan variable; repeatable
      --no-color         Disable ANSI color in the live console output

RUN OPTIONS
      --artifacts <dir>  Directory for run artifacts (overrides settings.artifacts)
      --dry-run          Resolve and print the selection without executing anything

EXIT CODES
  0 all selected cases passed    1 one or more cases did not pass
  2 usage/config/report error   3 unexpected internal error   130 canceled

EXAMPLES
  autotest run
  autotest run samples/basic/autotest.toml
  autotest run -c plan.toml --stage smoke --stage editor
  autotest run -c plan.toml --case "engine.*" --tag nightly
  autotest run -c plan.toml -D configuration=Release --artifacts out/at
  autotest list -c plan.toml --stage smoke
  autotest validate -c plan.toml
  autotest help run
""";

    public const string Run = """
USAGE
  autotest run [config.toml] [selection options] [run options]

Behavior:
  * Default selection is every enabled stage and enabled case in declaration order.
  * Naming a disabled stage or case with --stage/--case opts it in.
  * Every selected test case receives <artifacts>/runs/<runId>/cases/<caseId>/.
  * A process step stores <stepId>.stdout.log and <stepId>.stderr.log there.
  * Final reports (report.json, junit.xml, report.md) land in <artifacts>/runs/<runId>/.
  * Ctrl+C cancels cooperatively, kills running child process trees and returns 130.
""";

    public static string ForCommand(string command) => command switch
    {
        "run" => General + Environment.NewLine + Environment.NewLine + Run,
        _ => General,
    };
}
