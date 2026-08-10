Set shell = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
cmdPath = fso.BuildPath(fso.GetParentFolderName(WScript.ScriptFullName), "AppIconChanger-GUI.cmd")
command = """" & cmdPath & """ --no-pause"
shell.Run command, 0, False
