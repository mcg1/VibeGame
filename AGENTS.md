# Project rules for agents

## Keep the design tool in sync with the game design

If you implement a new design feature or game aspect (a new data type, field,
mechanic, building/material/process/monster/terrain property, etc.), you must
also update the design tool in `DesignTool\` so it can author that feature:

- Add or change the model in `DesignTool\DesignDocument.cs`, including
  `Validate()`, loading and saving (`Load`/`Files`), and `CreateInitial()`.
- Add or change the UI in `DesignTool\MainWindow.xaml`; prefer pickers over
  free text when the value refers to existing data.
- Update `design\game-data\*.json` so it matches `CreateInitial()`.
- Update the JSON reference in `DesignTool\README.md`.
- Add a check in `DesignTool.Tests\Program.cs` for new validation or loading
  behavior, and run it (see `DesignTool\README.md`).

A feature is not done until the design tool reflects it.
