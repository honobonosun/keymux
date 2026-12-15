# KeyMux probe: type into a textbox and log what actually lands (for B-plan remap check)
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probes\probe-remap-typing.ps1 -Seconds 40
# ASCII only.

param(
    [int]$Seconds = 40,
    [string]$Out = "$env:TEMP\keymux-remap-typing.log"
)

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Windows.Forms,System.Drawing -TypeDefinition @'
using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

public class KeyMuxRemapTyping : Form
{
    public TextBox Box;
    static StreamWriter _log;

    public KeyMuxRemapTyping(string path)
    {
        _log = new StreamWriter(path, false, Encoding.UTF8);
        _log.AutoFlush = true;

        Text = "KeyMux remap typing probe";
        Width = 640; Height = 200;
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;

        Box = new TextBox();
        Box.Multiline = true;
        Box.Dock = DockStyle.Fill;
        Box.Font = new System.Drawing.Font("Consolas", 14);
        Controls.Add(Box);
    }

    public void Finish()
    {
        var sb = new StringBuilder();
        foreach (char c in Box.Text) sb.Append("U+" + ((int)c).ToString("X4") + " ");
        _log.WriteLine("FINAL [" + Box.Text + "] " + sb.ToString());
        _log.WriteLine("DONE");
        _log.Close();
        Close();
    }
}
'@

$p = New-Object KeyMuxRemapTyping($Out)
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = $Seconds * 1000
$timer.Add_Tick({ $timer.Stop(); $p.Finish(); [System.Windows.Forms.Application]::ExitThread() })
$timer.Start()
$p.Add_Shown({ $p.Activate(); $p.Box.Focus() })
[System.Windows.Forms.Application]::Run($p)
Write-Output "log: $Out"
Get-Content $Out