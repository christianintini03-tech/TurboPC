using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

namespace TurboPC.Core;

public static class Cmd
{
	private static readonly Encoding Oem = GetOemEncoding();

	private static Encoding GetOemEncoding()
	{
		try
		{
			Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
			return Encoding.GetEncoding((int)Native.GetOEMCP());
		}
		catch
		{
			return Encoding.UTF8;
		}
	}

	public static async Task<(int ExitCode, string Output)> RunAsync(string file, string args, Action<string>? onLine = null, Encoding? encoding = null)
	{
		StringBuilder sb = new StringBuilder();
		ProcessStartInfo startInfo = new ProcessStartInfo(file, args)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			StandardOutputEncoding = (encoding ?? Oem),
			StandardErrorEncoding = (encoding ?? Oem)
		};
		using (Process p = new Process
		{
			StartInfo = startInfo
		})
		{
			p.OutputDataReceived += (object _, DataReceivedEventArgs e) =>
			{
				Handle(e.Data);
			};
			p.ErrorDataReceived += (object _, DataReceivedEventArgs e) =>
			{
				Handle(e.Data);
			};
			try
			{
				p.Start();
			}
			catch (Exception ex)
			{
				onLine?.Invoke("Errore: " + ex.Message);
				return (ExitCode: -1, Output: ex.Message);
			}
			p.BeginOutputReadLine();
			p.BeginErrorReadLine();
			await p.WaitForExitAsync().ConfigureAwait(continueOnCapturedContext: false);
			return (ExitCode: p.ExitCode, Output: sb.ToString());
		}
		void Handle(string? line)
		{
			if (line != null)
			{
				line = line.Replace("\0", "").TrimEnd();
				if (line.Length != 0)
				{
					lock (sb)
					{
						sb.AppendLine(line);
					}
					onLine?.Invoke(line);
				}
			}
		}
	}

	public static (int ExitCode, string Output) Run(string file, string args)
	{
		return Task.Run(() => RunAsync(file, args)).GetAwaiter().GetResult();
	}

	public static Task<(int ExitCode, string Output)> PowerShellAsync(string script, Action<string>? onLine = null)
	{
		string s = "$ProgressPreference='SilentlyContinue'; " + script;
		string text = Convert.ToBase64String(Encoding.Unicode.GetBytes(s));
		return RunAsync("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + text, onLine);
	}

	public static void Open(string target, string? args = null)
	{
		Process.Start(new ProcessStartInfo(target, args ?? "")
		{
			UseShellExecute = true
		});
	}
}
