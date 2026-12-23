using System;
using System.IO;
using System.Text;

namespace HyperCodex.Core;

// 单实例守卫：两个 HyperCodex 同时在跑会并发轮换同一批 refresh_token，直接触发刷新令牌冲突 / 会话失效。
// 用独占打开的锁文件实现（跨平台，进程退出/崩溃时操作系统自动释放句柄，不会留下死锁）。
public sealed class SingleInstance : IDisposable
{
    FileStream fs;

    SingleInstance(FileStream fs) { this.fs = fs; }

    public static SingleInstance TryAcquire(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, ".instance.lock");
            var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            try
            {
                fs.SetLength(0);
                var b = Encoding.UTF8.GetBytes(Environment.ProcessId.ToString());
                fs.Write(b, 0, b.Length);
                fs.Flush();
            }
            catch { }
            return new SingleInstance(fs);
        }
        catch (IOException)
        {
            // 文件被另一个进程独占打开 => 已有实例在运行
            return null;
        }
        catch
        {
            // 目录只读等其他原因：不阻止启动（返回不持锁的空实例）
            return new SingleInstance(null);
        }
    }

    public void Dispose()
    {
        try { fs?.Dispose(); } catch { }
        fs = null;
    }
}