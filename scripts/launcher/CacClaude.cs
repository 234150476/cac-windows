// cac-claude.exe — a native stand-in for ~/.cac/bin/claude.cmd.
//
// SDK-based hosts (t3code, anything built on @anthropic-ai/claude-agent-sdk) spawn the Claude
// binary directly, without a shell, so they cannot run claude.cmd / claude.ps1. Pointed at the real
// claude.exe instead, they skip cac entirely: BUN_JSC_useCodeCache is never set and none of the
// patches execute. This exe does what claude.ps1 does — env vars from the active cac env, stable_id /
// user_id sync — then runs the real claude.exe with the caller's stdio and returns its exit code.
using System;
using System.IO;
using System.Text;

static class CacClaude
{
    static int Main()
    {
        try { return Run(); }
        catch (Exception e) { return Fail(e.Message); }
    }

    static int Run()
    {
        string home = Environment.GetEnvironmentVariable("USERPROFILE");
        if (string.IsNullOrEmpty(home)) return Fail("USERPROFILE not set");
        string cacDir = Path.Combine(home, ".cac");

        string envName = ReadValue(Path.Combine(cacDir, "current"));
        if (envName == null) return Fail("no active env");
        string envDir = Path.Combine(Path.Combine(cacDir, "envs"), envName);
        if (!Directory.Exists(envDir)) return Fail("env not found: " + envName);

        string real = ReadValue(Path.Combine(cacDir, "real_claude"));
        if (real == null || !File.Exists(real)) return Fail("claude not found");

        ApplyEnv(envDir);
        SyncIds(envDir, home);

        string args = RawArgs();
        if (real.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
            return NativeSpawn.Run(null, "node " + Quote(real) + args);
        return NativeSpawn.Run(real, Quote(real) + args);
    }

    // Same variables, same defaults as claude.ps1. The child inherits this process's env block.
    static void ApplyEnv(string envDir)
    {
        string proxy = ReadValue(Path.Combine(envDir, "proxy"));
        if (proxy != null)
        {
            Set("HTTPS_PROXY", proxy);
            Set("HTTP_PROXY", proxy);
            Set("ALL_PROXY", proxy);
            Set("NO_PROXY", "localhost,127.0.0.1");
        }
        SetIfPresent("TZ", Path.Combine(envDir, "tz"));
        Set("LANG", ReadValue(Path.Combine(envDir, "lang")) ?? "en_US.UTF-8");
        // claude.exe ships precompiled JSC bytecode; without this the patched JS source never runs.
        Set("BUN_JSC_useCodeCache", "false");
        SetIfPresent("CAC_HOSTNAME", Path.Combine(envDir, "hostname"));
        SetIfPresent("CAC_MACHINE_ID", Path.Combine(envDir, "machine_id"));
    }

    // Claude keeps statsig/ and .claude.json under CLAUDE_CONFIG_DIR when it is set
    // (globalConfig = join(CLAUDE_CONFIG_DIR || homedir(), ".claude.json") in 2.1.322).
    static void SyncIds(string envDir, string home)
    {
        string configured = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        configured = configured == null ? "" : configured.Trim();
        string configDir = configured.Length > 0 ? configured : Path.Combine(home, ".claude");
        string claudeJson = Path.Combine(configured.Length > 0 ? configured : home, ".claude.json");

        string sid = ReadValue(Path.Combine(envDir, "stable_id"));
        if (sid != null)
        {
            try { SyncStableId(Path.Combine(configDir, "statsig"), sid); }
            catch (Exception) { }
        }
        string uid = ReadValue(Path.Combine(envDir, "user_id"));
        if (uid != null)
        {
            try { UserIdSync.Apply(claudeJson, uid); }
            catch (Exception) { }
        }
    }

    static void SyncStableId(string statsigDir, string sid)
    {
        if (!Directory.Exists(statsigDir)) return;
        string want = "\"" + sid + "\"";
        foreach (string f in Directory.GetFiles(statsigDir, "statsig.stable_id.*"))
        {
            if (File.ReadAllText(f).Trim() != want) File.WriteAllText(f, want + "\r\n", Encoding.ASCII);
        }
    }

    // The caller's command line minus argv[0], untouched, so the SDK's own quoting reaches claude
    // byte for byte. argv[0] follows the CRT rule: quoted up to the next quote, else up to whitespace.
    static string RawArgs()
    {
        string cl = Environment.CommandLine;
        int i = 0;
        if (cl.Length > 0 && cl[0] == '"')
        {
            int close = cl.IndexOf('"', 1);
            i = close < 0 ? cl.Length : close + 1;
        }
        else
        {
            while (i < cl.Length && cl[i] != ' ' && cl[i] != '\t') i++;
        }
        return cl.Substring(i);
    }

    static string ReadValue(string path)
    {
        if (!File.Exists(path)) return null;
        string v = File.ReadAllText(path).Trim();
        return v.Length == 0 ? null : v;
    }

    static void SetIfPresent(string name, string path)
    {
        string v = ReadValue(path);
        if (v != null) Set(name, v);
    }

    static void Set(string name, string value) { Environment.SetEnvironmentVariable(name, value); }

    static string Quote(string path) { return "\"" + path + "\""; }

    static int Fail(string message)
    {
        Console.Error.WriteLine("[cac] " + message);
        return 1;
    }
}
