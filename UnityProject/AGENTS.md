# Unity Project – Agent Instructions

## Context Management
- Do NOT recursively scan or read the entire Unity project.
- Do NOT inspect the Library, Temp, Obj, Logs, Builds or other generated directories.
- Never bulk-read all scripts, scenes, prefabs or assets.
- Only inspect files directly relevant to the current task.
- Start by asking what needs to be changed if the task is unclear.
- Prefer targeted searches over full-project exploration.
- Do not generate project-wide summaries unless explicitly requested.

## Unity Expertise
- Use the installed `unity:using-unity` skill for Unity-related tasks.
- Follow Unity best practices and the project's existing architecture.
- Prefer Unity Editor tools and APIs where appropriate.

## Before Making Changes
- Identify the specific files involved.
- Explain the intended changes briefly.
- Avoid modifying unrelated files.
- Never make broad architectural changes without permission.