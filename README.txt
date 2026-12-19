# FloatingMusicPlayer — visual update

This update replaces only:
- `MainWindow.xaml`
- `MainWindow.xaml.cs`

It adds:
- 62×62 compact mode.
- Smooth corner-anchored collapse/expand animation.
- Album-art-derived translucent card color.
- Continuously moving RGB gradient outline.
- Media-session startup after the window is shown.
- Avoids decoding the same album cover repeatedly.
- Expands away from the selected screen corner, keeping the full widget on-screen.
- Adds a position-lock button beside the close button.
- Playback progress now interpolates continuously between actual session timeline updates; periodic metadata polling no longer resets the position every second.

## Apply
Replace the two files in the existing repository. Keep your existing `.csproj`, `App.xaml`, `App.xaml.cs`, and GitHub Actions workflow unchanged.

`App.xaml` should retain `StartupUri="MainWindow.xaml"`.

The RGB effect is a moving animated gradient around the rounded outline. The window minimum is 62×62 so compact mode can shrink, while the maximum remains 390×154. The compact/expanded anchor calculations use the primary display's Windows working area.
