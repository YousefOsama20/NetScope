using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Security.AccessControl;
using System.ServiceProcess;
using Microsoft.Win32;

namespace NetScope
{
    static class Setup
    {
        const string AppsKey=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\NetScope";
        public static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"NetScope");
        public static readonly string DataFolder=Path.Combine(Folder,"Data");
        public static readonly string Installed=Path.Combine(Folder,"NetScope.exe");
        public static readonly string Source=Assembly.GetExecutingAssembly().Location;
        static readonly string Shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),"NetScope.lnk");
        static readonly string[] Assets={"WinDivert.dll","WinDivert64.sys","WinDivert-LICENSE.txt","LICENSE.txt","NOTICE.txt"};
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool MoveFileEx(string path,string target,int flags);

        static void ServiceCommand(string args)
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"sc.exe"),args) {
                UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true
            };
            using(var p=Process.Start(info))
            {
                string output=p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if(p.ExitCode!=0) throw new InvalidOperationException(output);
            }
        }

        static bool Registered()
        {
            using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\"+MonitorService.Key))
            {
                if(key==null) return false;
                string path=Convert.ToString(key.GetValue("ImagePath"));
                if(!string.Equals(path,"\""+Installed+"\" --service",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The service name is already in use.");
                return true;
            }
        }
        static void StopService()
        {
            using(var service=new ServiceController(MonitorService.Key))
            {
                if (service.Status!=ServiceControllerStatus.Stopped)
                {
                    if(service.Status!=ServiceControllerStatus.StopPending) service.Stop();
                    service.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(20));
                }
            }
        }
        public static int Elevate(string command)
        {
            using(var process=Process.Start(new ProcessStartInfo(Source,command) {Verb="runas",UseShellExecute=true}))
            {
                process.WaitForExit();
                return process.ExitCode;
            }
        }
        public static int LaunchInstall()
        {
            return Elevate("--install "+WindowsIdentity.GetCurrent().User.Value);
        }

        static void Extract(string asset)
        {
            using (Stream source=Assembly.GetExecutingAssembly().GetManifestResourceStream(asset))
            {
                string path=Path.Combine(Folder,asset);
                if (File.Exists(path))
                {
                    using(var hasher=System.Security.Cryptography.SHA256.Create())
                    using(var existing=File.OpenRead(path))
                        if(hasher.ComputeHash(source).SequenceEqual(hasher.ComputeHash(existing))) return;
                    source.Position=0;
                }
                using (var target=new FileStream(path,FileMode.Create,FileAccess.Write)) source.CopyTo(target);
            }
        }
        static void WriteShortcut()
        {
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic shortcut=shell.CreateShortcut(Shortcut);
            shortcut.TargetPath=Installed;
            shortcut.WorkingDirectory=Folder;
            shortcut.IconLocation=Installed+",0";
            shortcut.Save();
        }

        public static void Install(string owner)
        {
            var sid=new SecurityIdentifier(owner);
            if(!sid.IsAccountSid()) throw new InvalidOperationException("Invalid user.");
            bool registered=Registered();
            bool same=string.Equals(Installed,Source,StringComparison.OrdinalIgnoreCase);
            if (registered && !same) StopService();
            Directory.CreateDirectory(Folder);
            if ((File.GetAttributes(Folder)&FileAttributes.ReparsePoint)!=0) throw new IOException("Unexpected folder link.");
            if (!same)
            {
                if (File.Exists(Installed))
                {
                    string old=Installed+"."+Guid.NewGuid().ToString("N")+".old";
                    File.Move(Installed,old);
                    try { File.Delete(old); }
                    catch(IOException) { MoveFileEx(old,null,4); }
                    catch(UnauthorizedAccessException) { MoveFileEx(old,null,4); }
                }
                File.Copy(Source,Installed);
                foreach (string asset in Assets) Extract(asset);
            }
            var acl=new DirectorySecurity();
            acl.SetAccessRuleProtection(true,false);
            foreach(var account in new[]{WellKnownSidType.LocalSystemSid,WellKnownSidType.BuiltinAdministratorsSid})
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(account,null),FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
            if (Directory.Exists(DataFolder) && (File.GetAttributes(DataFolder)&FileAttributes.ReparsePoint)!=0) throw new IOException("Unexpected data link.");
            Directory.CreateDirectory(DataFolder,acl);
            Directory.SetAccessControl(DataFolder,acl);
            if (!registered || !same) File.WriteAllText(Path.Combine(Folder,"owner.sid"),sid.Value);
            if (!registered)
                ServiceCommand("create "+MonitorService.Key+" binPath= \"\\\""+Installed+"\\\" --service\" start= auto DisplayName= \"NetScope Network Monitor\"");
            try
            {
                using (var service=new ServiceController(MonitorService.Key))
                {
                    if (service.Status==ServiceControllerStatus.Stopped) service.Start();
                    service.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(20));
                }
                using (var key=Registry.LocalMachine.CreateSubKey(AppsKey))
                {
                    key.SetValue("DisplayName","NetScope");
                    key.SetValue("DisplayVersion",Updates.Current);
                    key.SetValue("DisplayIcon",Installed);
                    key.SetValue("UninstallString","\""+Installed+"\" --uninstall");
                    key.SetValue("NoModify",1,RegistryValueKind.DWord);
                    key.SetValue("NoRepair",1,RegistryValueKind.DWord);
                }
                WriteShortcut();
            }
            catch
            {
                if (!registered && Registered()) { StopService(); ServiceCommand("delete "+MonitorService.Key); }
                throw;
            }
        }

        public static void Remove()
        {
            if(Registered()) { StopService(); ServiceCommand("delete "+MonitorService.Key); }
            Registry.LocalMachine.DeleteSubKeyTree(AppsKey,false);
            File.Delete(Shortcut);
            foreach (string file in Assets.Concat(new[]{"owner.sid","NetScope.exe"}))
            {
                string path=Path.Combine(Folder,file);
                try { File.Delete(path); }
                catch(IOException) { MoveFileEx(path,null,4); }
                catch(UnauthorizedAccessException) { MoveFileEx(path,null,4); }
            }
        }
    }
}
