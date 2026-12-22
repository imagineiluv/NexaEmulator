using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using NexaEmulator.Configuration;

namespace NexaEmulator.Runtime
{
    /// <summary>서비스 계정(LocalService)이 파일을 읽고 기록 폴더에 쓸 수 있는지 본다. LocalSystem과 달리 사용자 폴더의 파일을 읽지 못한다.</summary>
    internal static class ServiceAccess
    {
        /// <summary>sc.exe obj=에 적는 계정.</summary>
        public const string Account = @"NT AUTHORITY\LocalService";

        /// <summary>icacls에 적는 이름(윈도우 언어와 관계없는 SID).</summary>
        public const string AccountSid = "S-1-5-19";

        /// <summary>LocalService로 돌 때 토큰에 드는 SID: 자신, Everyone, Authenticated Users, Users, SERVICE, LOCAL, 모든 서비스.</summary>
        private static readonly HashSet<string> TokenSids = new HashSet<string>(StringComparer.Ordinal)
        {
            AccountSid, "S-1-1-0", "S-1-5-11", "S-1-5-32-545", "S-1-5-6", "S-1-2-0", "S-1-5-80-0",
        };

        /// <summary>서비스가 읽을 파일: 실행 파일, 설정, 켜 둔 장치의 MAP·IOConfig·메모리 상태·워크플로우. 없는 파일은 뺀다.</summary>
        public static IReadOnlyList<string> FilesToRead(string exePath, string settingsPath, EmulatorSettings settings)
        {
            var files = new List<string> { exePath, settingsPath };
            foreach (var device in settings.Devices.Where(d => d.Enabled))
            {
                foreach (var file in new[] { device.MapFile, device.IoConfigFile, device.SnapshotFile })
                    if (settings.Resolve(file) is string path) files.Add(path);
                if (settings.Resolve(device.WorkflowFolder) is string folder && Directory.Exists(folder))
                    files.AddRange(Directory.EnumerateFiles(folder, "*.workflow"));
            }

            return files.Where(File.Exists).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>LocalService가 읽을 수 있는지. 권한을 보지 못하면 읽을 수 있다고 본다(띄울 때 오류가 기록에 남는다).</summary>
        public static bool CanRead(string path)
        {
            if (IsNetwork(path)) return false;
            try
            {
                var rules = new FileInfo(path).GetAccessControl(AccessControlSections.Access).GetAccessRules(true, true, typeof(SecurityIdentifier));
                FileSystemRights allowed = 0, denied = 0;
                foreach (FileSystemAccessRule rule in rules)
                {
                    if ((rule.PropagationFlags & PropagationFlags.InheritOnly) != 0 || !TokenSids.Contains(rule.IdentityReference.Value)) continue;
                    if (rule.AccessControlType == AccessControlType.Allow) allowed |= rule.FileSystemRights;
                    else denied |= rule.FileSystemRights;
                }

                return (allowed & ~denied & FileSystemRights.ReadData) != 0;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SystemException && !(ex is OutOfMemoryException))
            {
                return true;
            }
        }

        /// <summary>폴더를 만들고 LocalService에 그 폴더와 아래의 수정 권한을 더한다. 다른 권한은 그대로 둔다.</summary>
        public static void GrantModify(string folder)
        {
            var info = Directory.CreateDirectory(folder);
            var security = info.GetAccessControl(AccessControlSections.Access);
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(AccountSid), FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            info.SetAccessControl(security);
        }

        /// <summary>네트워크 경로와 네트워크 드라이브. LocalService는 네트워크에 익명으로 붙고, 사용자의 드라이브 문자가 없다.</summary>
        private static bool IsNetwork(string path)
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root)) return false;
            if (root!.StartsWith(@"\\", StringComparison.Ordinal)) return true;
            try
            {
                return new DriveInfo(root).DriveType == DriveType.Network;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
