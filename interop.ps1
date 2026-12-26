Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class ImportUIA:ITypeLibImporterNotifySink {
 [DllImport("oleaut32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
 static extern void LoadTypeLibEx(string path,int mode,[MarshalAs(UnmanagedType.Interface)] out object lib);
 public void ReportEvent(ImporterEventKind k,int code,string msg){}
 public System.Reflection.Assembly ResolveRef(object lib){return null;}
 public static void Build(){
   object lib;LoadTypeLibEx("UIAutomationCore.dll",2,out lib);
   var a=new TypeLibConverter().ConvertTypeLibToAssembly(lib,"NativeUIA.dll",TypeLibImporterFlags.None,new ImportUIA(),null,null,null,null);
   a.Save("NativeUIA.dll");
 }
}
"@
[Environment]::CurrentDirectory=$PSScriptRoot
[ImportUIA]::Build()
