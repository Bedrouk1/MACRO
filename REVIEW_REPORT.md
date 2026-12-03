# Source and QA report — 1.2.0

The previous 1.1.0 review identified that Settings was informational only, profile management did not exist, activity history was an in-memory 20-entry queue, hotkeys were fixed and the farming/input behavior had not been enhanced in that review.

This update implements those missing workspace and persistence features in source and improves the Auto Clicker execution model. Structural validation has been executed. Runtime behavior must still be accepted on Windows because this environment does not contain the .NET SDK or WPF runtime.

See `FINAL_REVIEW.md` for implemented changes, verified checks, limitations and the Windows acceptance checklist.
