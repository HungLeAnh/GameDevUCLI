Payloads recorded from a live Unity 2022.3 Editor through `ucli call <tool> ... --json`
(the `result.data` of each bridge reply), 2026-12-02.

Not recordable without breaking the project, so shaped after real output:
- `console_compile_errors.json`: the `message` lines are verbatim from Editor.log (real CS0117 errors);
  the surrounding entry shape is the real `read_console format=json` shape. The last entry is a real
  non-compile exception.
- `exec_compile_error.json`: real `data` of a failed `execute_code` (captured from `return foo bar;`).
- Failing-test payloads are derived in tests from `test_job_passed.json` using the serializer shape in
  `TestRunnerService.cs` (`name`, `fullName`, `state`, `message`, ...).
- `i2_sample.asset`: verbatim lines of the real I2 language source (two terms incl. Vietnamese / Korean / Thai
  `\xNN` `\uNNNN` double-quoted scalars folded over several lines, and a single-quoted scalar that runs over a
  blank line and closes at column 0), its `mLanguages` list and the file header.
- `nunit_results.xml`: NUnit 3 result XML in the shape Unity's `-testResults` writes (one failing and one ignored test).
- `test_job_failed_assertions.json`: a `get_test_job` reply for a run with failing assertions, shaped after
  the Test Runner job serializer the Editor package used before ucli's own bridge: `status: failed`, `error: null`, `result: null`,
  failures in `progress.failures_so_far`.
