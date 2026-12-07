using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

// 버전은 여기 한 곳에서만 바꾼다 (tools\release.ps1이 읽음). 맥 publish는 exe의 ProductVersion(= InformationalVersion)을 읽어 받기 페이지에 표시.

[assembly: AssemblyTitle("WoW Addon Backup")]
[assembly: AssemblyProduct("WoW Addon Backup")]
[assembly: AssemblyDescription("WoW Forever add-on and WTF backup/restore")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0")]
[assembly: ComVisible(false)]
[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]
