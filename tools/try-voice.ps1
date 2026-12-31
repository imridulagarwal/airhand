param([string]$Exe, [string[]]$Say, [int]$After = 6000)
# Holds left Alt, the usual talk key, on the real app, plays sentences through the speakers and shows what the bar says.
$env:DOTNET_ROOT = "$PSScriptRoot\dotnet"
Add-Type -AssemblyName System.Speech, UIAutomationClient, UIAutomationTypes
Add-Type 'using System;using System.Runtime.InteropServices;public class K{[DllImport("user32.dll")]public static extern void keybd_event(byte v,byte s,uint f,IntPtr e);[StructLayout(LayoutKind.Sequential)]public struct L{public uint s,t;}[DllImport("user32.dll")]public static extern bool GetLastInputInfo(ref L l);public static uint Ms(){var l=new L{s=8};GetLastInputInfo(ref l);return (uint)Environment.TickCount-l.t;}}'
$p = Get-Process Airhand -ErrorAction SilentlyContinue | Select-Object -First 1; $mine = $false
if (-not $p) { $p = Start-Process $Exe -PassThru; $mine = $true; Start-Sleep 5 }
$c = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty), $p.Id
$bar = [Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', $c)
$tc = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty), ([Windows.Automation.ControlType]::Text)
function Read-Bar { ($bar.FindAll('Descendants', $tc) | ForEach-Object { $_.Current.Name } | Where-Object { $_.Length -gt 1 -and $_ -notmatch '^(Ask or tell|Stop$)' }) -join ' | ' }
$wav = "$env:TEMP\airhand-say.wav"
try {
    foreach ($line in $Say) {
        for ($i = 0; $i -lt 50 -and [K]::Ms() -lt 3000; $i++) { Start-Sleep -Milliseconds 500 }
        if ([K]::Ms() -lt 3000) { 'skipped: somebody is using the computer'; break }
        $v = New-Object System.Speech.Synthesis.SpeechSynthesizer; $v.Volume = 45; $v.SetOutputToWaveFile($wav); $v.Speak($line); $v.Dispose()
        $long = [int]((Get-Item $wav).Length / 44.1)
        "SAY: $line"; $clock = [Diagnostics.Stopwatch]::StartNew(); $last = ''; $up = $false; $s = New-Object Media.SoundPlayer $wav
        [K]::keybd_event(0xA4, 0x38, 0, [IntPtr]::Zero)
        try {
            Start-Sleep -Milliseconds 600; $s.Play()
            while ($clock.ElapsedMilliseconds -lt 600 + $long + $After) {
                if (-not $up -and $clock.ElapsedMilliseconds -gt 600 + $long) { [K]::keybd_event(0xA4, 0x38, 2, [IntPtr]::Zero); $up = $true; "  $($clock.ElapsedMilliseconds) ms  (key up)" }
                $x = Read-Bar; if ($x -ne $last) { "  $($clock.ElapsedMilliseconds) ms  $x"; $last = $x }; Start-Sleep -Milliseconds 80
            }
        } finally { if (-not $up) { [K]::keybd_event(0xA4, 0x38, 2, [IntPtr]::Zero) } }
    }
} finally { if ($mine -and -not $p.HasExited) { $p.Kill() }; Remove-Item $wav -ErrorAction SilentlyContinue }
Get-Content "$env:APPDATA\Airhand\voice.log" -Tail 22 -ErrorAction SilentlyContinue
