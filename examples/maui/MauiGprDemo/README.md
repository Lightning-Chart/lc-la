# LightningChart MAUI Example

A .NET MAUI example that replays a simulated ground-penetrating radar capture. The scrolling heatmap shows signal amplitude across traces, and the chart below shows the waveform for a single trace.

Learn more: [LightningChart documentation](https://lightningchart.com/lc-la/docs/)

![MAUI gpr demo example](./images/MauiGprDemo.png)

## Prerequisites

- For Windows, Windows 10 build 19041 or later
- For Android, the MAUI Android workload and a running emulator or a connected device with USB debugging enabled
- .NET 10 SDK with the MAUI workload
- LightningChart JS license key ([get one here](https://lightningchart.com/js-charts/))

Install the MAUI workload if needed:
```powershell
dotnet workload install maui
```

## Build and Run

1. Clone the repository:
   ```powershell
   git clone https://github.com/Lightning-Chart/lc-la.git
   cd lc-la
   ```

   If you already have the repository, open a terminal in its root folder.

2. Install dependencies:
   ```powershell
   npm install
   ```

3. Copy `.env.example` to `.env` in the repository root and set `LCJS_LICENSE_KEY` to your license key. The launcher uses this same key for Windows and Android. The Android Debug build includes the key for local testing.
4. From the repository root, run:

   ```powershell
   npm run dev
   ```

    Select ".NET MAUI", then "GPR heatmap demo", then choose "Windows" or "Android". For Android, start the emulator or connect your device before launching the example.

5. The simulated capture starts replaying when the app opens. Select **Show full capture** to view all 2,048 traces. Use **Pause** and **Replay** to pause or resume playback. **Reset replay** clears the display and restores the default settings. Changes to the controls take effect when you select **Apply settings**.