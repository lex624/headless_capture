using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal static class SshTransfer {
    internal const int MaxBytes = 32 * 1024 * 1024;

    // The SSH login and interactive receiver must belong to the same Windows user.
    // The helper connects locally, streams exactly one frame, and waits for acceptance.
    const string Bridge = @"
$ErrorActionPreference='Stop'
try {
  $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
  $pipe=[IO.Pipes.NamedPipeClientStream]::new('.','ScreenshotToChat-'+$sid,'InOut')
  $pipe.Connect(4000)
  $line=[Console]::In.ReadLine()
  if(!$line -or $line.Length -gt 44739244){throw 'Invalid screenshot size.'}
  $png=[Convert]::FromBase64String($line)
  $length=[BitConverter]::GetBytes([int]$png.Length)
  $pipe.Write($length,0,4)
  $pipe.Write($png,0,$png.Length)
  $pipe.Flush()
  if($pipe.ReadByte() -ne 1){throw 'Receiver did not accept this screenshot.'}
} catch {[Console]::Error.WriteLine($_.Exception.Message); exit 1}
finally {if($pipe){$pipe.Dispose()}}
";

    internal static async Task Send(string host, byte[] png, CancellationToken cancel) {
        if (!Regex.IsMatch(host, @"\A[A-Za-z0-9_][A-Za-z0-9_.@-]{0,254}\z"))
            throw new ArgumentException("Enter an SSH host alias or user@hostname.");
        if (png.Length > MaxBytes) throw new IOException("Screenshot exceeds 32 MiB.");
        var args = "-T -o BatchMode=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=6 " +
            host + " powershell.exe -NoLogo -NoProfile -NonInteractive -EncodedCommand " +
            Convert.ToBase64String(Encoding.Unicode.GetBytes(Bridge));
        var start = new ProcessStartInfo("ssh.exe",args) {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true,
            RedirectStandardError=true, RedirectStandardOutput=true
        };
        using (var process = Process.Start(start))
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
            timeout.CancelAfter(30000);
            using (timeout.Token.Register(delegate {
                try { process.Kill(); } catch (InvalidOperationException) {}
            })) {
                Task<string> errors = process.StandardError.ReadToEndAsync();
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                try {
                    using (var input = process.StandardInput.BaseStream) {
                        byte[] line = Encoding.ASCII.GetBytes(Convert.ToBase64String(png) + "\n");
                        await input.WriteAsync(line,0,line.Length).ConfigureAwait(false);
                    }
                } catch (IOException) { if (!process.HasExited && !timeout.IsCancellationRequested) throw; }
                await Task.WhenAll(errors,output).ConfigureAwait(false);
                await Task.Run((Action)process.WaitForExit).ConfigureAwait(false);
                if (timeout.IsCancellationRequested) throw new IOException("SSH transfer cancelled or timed out.");
                if (process.ExitCode != 0) throw new IOException("SSH delivery failed. " + errors.Result.Trim());
            }
        }
    }

    internal static NamedPipeServerStream OpenReceiver() {
        var sid = WindowsIdentity.GetCurrent().User;
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new PipeAccessRule(sid,PipeAccessRights.FullControl,AccessControlType.Allow));
        return new NamedPipeServerStream("ScreenshotToChat-"+sid.Value,PipeDirection.InOut,1,
            PipeTransmissionMode.Byte,PipeOptions.Asynchronous,65536,1024,acl);
    }

    internal static async Task<byte[]> ReadFrame(Stream pipe) {
        byte[] header = new byte[4];
        await ReadExactly(pipe,header);
        int length = BitConverter.ToInt32(header,0);
        if(length < 24 || length > MaxBytes) throw new InvalidDataException("Invalid SSH screenshot length.");
        byte[] data = new byte[length];
        await ReadExactly(pipe,data);
        if (BitConverter.ToUInt32(data,0)!=0x474E5089 || BitConverter.ToUInt32(data,4)!=0x0A1A0A0D)
            throw new InvalidDataException("Expected a PNG screenshot.");
        return data;
    }

    static async Task ReadExactly(Stream input, byte[] bytes) {
        int pos=0;
        while(pos<bytes.Length) {
            int n=await input.ReadAsync(bytes,pos,bytes.Length-pos);
            if(n==0) throw new EndOfStreamException("SSH screenshot was interrupted.");
            pos+=n;
        }
    }
}
