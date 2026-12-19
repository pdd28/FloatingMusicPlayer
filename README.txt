Floating Music Player v2 source
================================
Upload/replace the project files in your GitHub repository, preserving .github/workflows/build.yml.
Commit to main; GitHub Actions will publish a self-contained win-x64 artifact.

Changes:
- Fixed expanded size: 390 x 154; resizing disabled.
- On mouse leave, compact cover-only mode (62 x 62 window, 54 x 54 cover); hover expands.
- Manual window resizing is disabled.
- Playback clock extrapolates smoothly between Windows media-session timeline updates and freezes on pause.
- Rounded controls with hover/pressed states.
- Purple modern progress slider.

Note: WPF resize grip can be used in expanded mode. Collapsed state intentionally has no track controls visible.
