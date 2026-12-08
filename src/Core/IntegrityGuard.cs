using System.Text;

namespace AntigravityZhUpdater;

public static class IntegrityGuard
{
    // Electron's published fuse wire: sentinel + numeric version + byte length + states.
    // https://github.com/electron/fuses/blob/main/src/config.ts
    private static readonly byte[] Sentinel = Encoding.ASCII.GetBytes("dL7pKGdnNz796PbbjQWNKmHXBZaB9tsX");
    public static (bool Allowed, string Message) Check(string executable)
    {
        if (!File.Exists(executable)) return (false, "找不到 Antigravity.exe，請重新選擇安裝位置。");
        using var stream = File.OpenRead(executable);
        if (stream.Length < 64 || stream.ReadByte() != 'M' || stream.ReadByte() != 'Z') return (false, "不是可識別的 Windows 應用程式。");
        stream.Position = 0;
        var buffer = new byte[1024 * 1024 + 512]; int carry = 0; int n;
        while ((n = stream.Read(buffer, carry, buffer.Length - carry)) > 0)
        {
            int size = carry + n;
            for (int i = 0; i <= size - Sentinel.Length - 7; i++)
            {
                if (!buffer.AsSpan(i, Sentinel.Length).SequenceEqual(Sentinel)) continue;
                int start = i + Sentinel.Length;
                int count = buffer[start + 1];
                if (buffer[start] != 1 || count < 5 || start + 2 + count > size) continue;
                byte integrity = buffer[start + 2 + 4];
                if (integrity == (byte)'1') return (false, "此版本啟用了封裝簽章檢查，不能使用目前的中文化方式；保留官方程式。");
                if (integrity == (byte)'0') return (true, "封裝完整性政策允許進行本機修補。");
                return (false, "此版本的完整性政策未知，暫不修改。");
            }
            carry = Math.Min(512, size); Buffer.BlockCopy(buffer, size - carry, buffer, 0, carry);
        }
        return (false, "無法識別這版 Electron 的封裝政策，暫不自動套用。");
    }
}
