#define AppVer "1.1.5.0"
#define AppVerShort "1.1.5"

[Setup]
AppId={{F9D7C2A1-4E8B-4B23-9D5C-3F2A1E6B9D78}
AppName=SkyPeek
AppVersion={#AppVer}
UninstallDisplayName=SkyPeek
AppPublisher=crustyoldhuman
AppPublisherURL=https://www.twitch.tv/crustyoldhuman
DisableWelcomePage=no
DisableDirPage=no
UsePreviousAppDir=yes
DirExistsWarning=no
ArchitecturesInstallIn64BitMode=x64compatible
LicenseFile=LICENSE.txt
Compression=lzma2
SolidCompression=yes
OutputDir=BuildOutputs
OutputBaseFilename=SkyPeek_{#AppVer}_Setup
DefaultDirName={autopf}\SkyPeek
DisableProgramGroupPage=yes
PrivilegesRequired=admin
VersionInfoVersion=1.0.0.0
VersionInfoDescription=SkyPeek Setup Wizard

; [Styling]
WizardStyle=modern includetitlebar hidebevels dynamic windows11
; The big image on the left\/
WizardImageFile=SideImage.png
WizardImageFileDynamicDark=SideImage.png
; The small logo in the top right\/
WizardSmallImageFile=TopImage.png
WizardSmallImageFileDynamicDark=TopImage.png
SetupIconFile=SkyPeek\IconLogo.ico
UninstallDisplayIcon={app}\IconLogo.ico
WizardBackImageFile=SetupBackground.png
WizardBackImageFileDynamicDark=SetupBackground.png
WizardBackImageOpacity=100

[LangOptions]
WelcomeFontName=Trebuchet MS
WelcomeFontSize=14
DialogFontSize=10

[Files]
Source: "BuildOutputs\Publish\SkyPeek.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "SkyPeek\IconLogo.ico"; DestDir: "{app}"; Flags: ignoreversion
; Explicitly exclude settings.json so it drops to LocalAppData instead of locking the file in Program Files
Source: "BuildOutputs\Publish\*.json"; DestDir: "{app}"; Excludes: "SkyPeekSettings.json"; Flags: onlyifdoesntexist recursesubdirs skipifsourcedoesntexist

[Icons]
Name: "{autoprograms}\SkyPeek"; Filename: "{app}\SkyPeek.exe"; IconFilename: "{app}\IconLogo.ico"; AppUserModelID: "crustyoldhuman.SkyPeek"; AppUserModelToastActivatorCLSID: "A6E4D91B-7C3F-4E2A-9B81-5D2F1C8A4E63"
Name: "{autodesktop}\SkyPeek"; Filename: "{app}\SkyPeek.exe"; Tasks: desktopicon; IconFilename: "{app}\IconLogo.ico"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional icons:"; Flags: unchecked

[Messages]
SetupWindowTitle=SkyPeek v{#AppVer} Installation
WelcomeLabel1=SkyPeek v{#AppVerShort}%nTake a peek into your weather
WelcomeLabel2=Welcome to the SkyPeek self-installation wizard!%n%nPlease close other programs before using this installer.
ClickNext=Click "Next" below to proceed with the installation process.
WizardLicense=SkyPeek License Agreement
LicenseLabel=You must accept the terms before continuing with the installation
LicenseLabel3=SkyPeek is free, open-source software. You may use or modify it however you like, provided any distributed versions are shared under the same open-source terms.
LicenseAccepted=Accept license agreement
LicenseNotAccepted=Reject license agreemEnt
WizardSelectDir=Where do you want to install SkyPeek?
SelectDirectoryLabel= 
SelectDirLabel3=To install to the default location click "Next" at the bottom to proceed.
SelectDirBrowseLabel=To install a custom location click the "Browse" button below and select your installation folder.
BrowseDialogTitle=SkyPeek Installation Location
BrowseDialogLabel=Select the location to install SkyPeek from the folders below
DiskSpaceMBLabel=SkyPeek needs at least [mb] MB of disk space
CannotInstallToNetworkDrive=SkyPeek does not support installing to network drives
CannotInstallToUNCPath=SkyPeek does not support installing to UNC paths
DirExists=The installation path to %1 already exists! If you're trying to reinstall/update SkyPeek this is probably fine. If not, beware of the contents getting overwritten!%n%nShould we continue installing SkyPeek to this location?
WizardSelectTasks= 
SelectTasksDesc= 
SelectTasksLabel2=Would you like a shortcut to SkyPeek installed on your desktop?
ReadyLabel1= 
ReadyLabel2a=When you're ready, click "Install" below to start the file transfer.
WizardInstalling=Transferring SkyPeek program files...
InstallingLabel=This goes here...that goes there...we need this...oh—that's important...can't forget that...
WizardPreparing= Installation interrupted
PreparingDesc=SkyPeek is already running on your machine. We'll need to fix that to continue with installation
ApplicationsFound=Shut down the running copy of SkyPeek yourself, or select "Close SkyPeek for me" from the options below
CloseApplications=Close SkyPeek for me
DontCloseApplications=Keep it open. I enjoy failure
WizardReady=SkyPeek is ready to install!
FinishedHeadingLabel=SkyPeek {#AppVerShort}, acquired!
FinishedLabel=Installation complete! SkyPeek has successfully been installed on your machine. Thank you for trying out my program.
ClickFinish=Click "Finish" below to start using SkyPeek immediately.%nHappy Peeking! 
ExitSetupTitle=Installation interrupted
ExitSetupMessage=Are you sure you want to exit the SkyPeek installation?
ConfirmUninstall=Do you really want to remove SkyPeek?%n%nClick "Yes" to uninstall SkyPeek%nClick "No" to keep SkyPeek
UninstallAppFullTitle=SkyPeek Uninstallation
UninstalledAll=SkyPeek has been removed from your system
WizardUninstalling=Cleaning up this...getting rid of that...
UninstallStatusLabel=If you ever need me again I'll always be here, peeking at the weather
StatusUninstalling=Removing SkyPeek files...
SetupAlreadyRunning=SkyPeek Installation is already running

[CustomMessages]
CreateDesktopIcon=Create desktop shortcut

[Run]
Filename: "{app}\SkyPeek.exe"; Description: "Launch SkyPeek"; Flags: nowait postinstall skipifsilent runasoriginaluser
Filename: "https://www.twitch.tv/crustyoldhuman"; Description: "Check out Crustyoldhuman's Twitch"; Flags: shellexec runasoriginaluser postinstall unchecked
Filename: "https://www.youtube.com/@crustyoldhuman"; Description: "Check out Crustyoldhuman's YouTube"; Flags: shellexec runasoriginaluser postinstall unchecked

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, 'Software\Classes\AppUserModelId\crustyoldhuman.SkyPeek');
    RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, 'Software\Classes\CLSID\{A6E4D91B-7C3F-4E2A-9B81-5D2F1C8A4E63}');

    if DirExists(ExpandConstant('{localappdata}\SkyPeek')) then
    begin
      if MsgBox('Do you want to completely remove your saved SkyPeek locations and settings?' + #13#10#13#10 + 'Choose "No" if you want to keep your data.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = idYes then
      begin
        DelTree(ExpandConstant('{localappdata}\SkyPeek'), True, True, True);
      end;
    end;
  end;
end;