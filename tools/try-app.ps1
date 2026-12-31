param([string]$Exe, [string[]]$Lines, [int]$Wait = 1500)
# Uses the real app like a person would: shortcut, type, Enter. Only when a folder window that the test opened is in front.
$env:DOTNET_ROOT = "$PSScriptRoot\dotnet"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
Add-Type 'using System;using System.Text;using System.Runtime.InteropServices;public class J{[StructLayout(LayoutKind.Sequential)]public struct L{public uint s,t;}[DllImport("user32.dll")]public static extern bool GetLastInputInfo(ref L l);public static uint Ms(){var l=new L{s=8};GetLastInputInfo(ref l);return (uint)Environment.TickCount-l.t;}[DllImport("user32.dll")]public static extern IntPtr GetForegroundWindow();[DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);[DllImport("user32.dll",CharSet=CharSet.Unicode)]public static extern int GetWindowText(IntPtr h,StringBuilder b,int n);public static string Front(){var b=new StringBuilder(300);GetWindowText(GetForegroundWindow(),b,300);return b.ToString();}}'
for ($i = 0; $i -lt 60 -and [J]::Ms() -lt 5000; $i++) { Start-Sleep -Milliseconds 500 }
if ([J]::Ms() -lt 5000) { 'skipped: somebody is using the computer'; return }
$folder = (New-Object -ComObject Shell.Application).Windows() | Where-Object { $_.LocationURL -eq 'file:///C:/Windows/Media' } | Select-Object -First 1
if ($folder) { [Windows.Forms.SendKeys]::SendWait('%'); [Windows.Forms.SendKeys]::SendWait('%'); $null = [J]::SetForegroundWindow([IntPtr]$folder.HWND) } else { explorer.exe C:\Windows\Media }
Start-Sleep 2
$p = Start-Process $Exe -PassThru; Start-Sleep 5
"front after start: $([J]::Front())"
$cond = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty), $p.Id
$bar = [Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', $cond)
try {
    foreach ($line in $Lines) {
        if ([J]::Front() -notmatch '^Media') { "stopped: '$([J]::Front())' is in front"; break }
        [Windows.Forms.SendKeys]::SendWait('^+ '); Start-Sleep -Milliseconds 500
        if ([J]::Front() -ne 'Airhand') { "the shortcut didn't open the bar: $([J]::Front())"; break }
        [Windows.Forms.SendKeys]::SendWait("$line{ENTER}"); Start-Sleep -Milliseconds $Wait
        $all = $bar.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.ControlType.ProgrammaticName -match 'Text|Button' } | ForEach-Object { $_.Current.Name } | Select-Object -Unique
        "$line -> $($all -join ' | ')   [front: $([J]::Front())]"
    }
}
finally { if (-not $p.HasExited) { $p.Kill() } }
