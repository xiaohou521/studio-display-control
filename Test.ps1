param([switch]$Connected,[switch]$ExerciseHardware)
$ErrorActionPreference='Stop'
if ($PSScriptRoot) { Set-Location $PSScriptRoot }
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Xaml,System.Windows.Forms
$lib=[Reflection.Assembly]::LoadFrom((Resolve-Path .\StudioDisplayControl.exe).Path)
function Assert-Studio($value,$name) { if(!$value){throw "FAILED $name"};"OK $name" }
function Wait-ForUI([int]$delay){
  $frame=New-Object Windows.Threading.DispatcherFrame
  $timer=New-Object Windows.Threading.DispatcherTimer
  $timer.Interval=[TimeSpan]::FromMilliseconds($delay)
  $timer.add_Tick({$timer.Stop(); $frame.Continue=$false})
  $timer.Start()
  [Windows.Threading.Dispatcher]::PushFrame($frame)
}
function Invoke-ControlButton($name){
  $control=$w.FindName($name)
  if(!$control.IsEnabled){throw "$name disabled"}
  $control.RaiseEvent((New-Object Windows.RoutedEventArgs([Windows.Controls.Button]::ClickEvent)))
}
$testDir=Join-Path ([IO.Path]::GetTempPath()) ('StudioDisplayTest-'+[guid]::NewGuid().ToString("N"))
[StudioBrightness.Preferences]::FileName=Join-Path $testDir 'prefs.xml'
$p=New-Object StudioBrightness.Preferences
Assert-Studio ($p.IsNight(1320) -and $p.IsNight(419) -and !$p.IsNight(420) -and !$p.IsNight(1319)) 'overnight schedule'
$p.Start=600;$p.End=720
Assert-Studio ($p.IsNight(600) -and !$p.IsNight(599) -and !$p.IsNight(720)) 'daytime schedule'
Assert-Studio (([StudioBrightness.Preferences]::Parse('22:00') -eq 1320) -and ([StudioBrightness.Preferences]::Parse('25:00') -lt 0)) 'clock input'
$p.Scenes[0].Light=42;$p.Save();$p.Save()
Assert-Studio (([StudioBrightness.Preferences]::Load()).Scenes[0].Light -eq 42) 'preferences save and replace'
$p.Scenes[0].Light=200;$p.Save()
Assert-Studio (([StudioBrightness.Preferences]::Load()).Scenes[0].Light -eq 40) 'invalid preferences rejected'
foreach($n in 0..100){if([StudioBrightness.Panel]::ToPercent([StudioBrightness.Panel]::ToRaw($n)) -ne $n){throw "curve $n"}}
"OK 101 brightness steps"
# Synthetic Windows paths and HID value capabilities. No physical device is needed.
$internal=[Reflection.BindingFlags]'NonPublic,Static'
$product=[StudioBrightness.Panel].GetMethod('Product',$internal)
$valid=[StudioBrightness.Panel].GetMethod('ValidBrightness',$internal)
$testPaths=@(
  @('\\?\hid#vid_05ac&pid_1114&mi_07#test',0x1114),
  @('\\?\HID#VID_05AC&PID_1116&MI_07&COL01#test',0x1116),
  @('\\?\hid#vid_05ac&pid_1118&mi_07&col01#test',0x1118),
  @('\\?\hid#vid_05ac&pid_11140&mi_07#test',0),
  @('\\?\hid#vid_ffff&pid_1116&mi_07#test',0),
  @('\\?\hid#vid_05ac&pid_9243&mi_07#test',0)
)
foreach($test in $testPaths) {
  $result=$product.Invoke($null,[object[]]@($test[0]))
  Assert-Studio ($result -eq $test[1]) "model match $($test[0])"
}
$cap=[UInt16[]]::new(32)
$cap[0]=1;$cap[1]=128;$cap[4]=7
$field=[byte[]]::new(72)
$field[0]=130;$field[2]=1;$field[18]=32;$field[20]=1
[BitConverter]::GetBytes([int]400).CopyTo($field,40)
[BitConverter]::GetBytes([int]60000).CopyTo($field,44)
foreach($len in 5,7,9,4,5000){
  $cap[4]=$len
  $ok=$valid.Invoke($null,[object[]]@($cap,$field))
  Assert-Studio ($ok -eq ($len -ge 5 -and $len -le 4096)) "feature length $len"
}
$cap[4]=7
foreach($offset in 0,2,18,20,40,44){
  $v=$field[$offset]
  $field[$offset]=0
  Assert-Studio (!$valid.Invoke($null,[object[]]@($cap,$field))) "invalid HID field $offset rejected"
  $field[$offset]=$v
}
$reference=New-Object StudioBrightness.Reference
$reference.Name='Apple Display (P3-600 nits)'
Assert-Studio $reference.General 'standard general preset'
$reference.Name='Apple XDR Display (P3-2000 nits)'
Assert-Studio $reference.General 'XDR general preset'
$reference.Name='Photography (P3-D65)'
Assert-Studio (!$reference.General) 'calibrated preset'
if(!$Connected -and !$ExerciseHardware){
  $demo=New-Object StudioBrightness.ControlWindow($true)
  $type=$demo.GetType()
  $flags=[Reflection.BindingFlags]'NonPublic,Instance'
  $sample=[Activator]::CreateInstance($type.GetNestedType('Snapshot',[Reflection.BindingFlags]::NonPublic),$true)
  $sample.Light=9000
  foreach($pidText in '1114','1118','1116'){
    $sample.Path='\\?\hid#vid_05ac&pid_'+$pidText+'&mi_07#test'
    $type.GetMethod('Adopt',$flags).Invoke($demo,[object[]]@($sample))
    $isXdr=$pidText -eq '1116'
    $label=$demo.Window.FindName('DeviceName').Text
    Assert-Studio (($label -eq 'Studio Display XDR') -eq $isXdr) "model label $pidText"
    Assert-Studio (($demo.Window.FindName('Hz120').Visibility -eq 'Visible') -eq $isXdr) "120 Hz visibility $pidText"
    Assert-Studio $demo.Window.FindName('Bar').IsEnabled "brightness control $pidText"
  }
  [IO.File]::Delete([StudioBrightness.Preferences]::FileName)
  [IO.Directory]::Delete($testDir,$false)
  return
}
$orig=[StudioBrightness.Panel]::Read()
$mode=[StudioBrightness.Panel]::CurrentMode()
$sound=[StudioBrightness.Audio]::Read($false)
$mic=[StudioBrightness.Audio]::Read($true)
$wapp=New-Object Windows.Application
$main=New-Object StudioBrightness.ControlWindow($false)
$w=$main.Window
$w.Show()
try {
  Wait-ForUI 1000
  "UI "+$w.FindName('State').Text+" "+$w.FindName('Level').Text
  Assert-Studio ([StudioBrightness.Panel]::Read() -eq $orig) 'no change at startup'
  Invoke-ControlButton 'SaveScene'
  $options=$w.FindName('Options')
  Assert-Studio ($options.Children.Count -eq 4) 'scene editor'
  $options.Children[0].RaiseEvent((New-Object Windows.RoutedEventArgs([Windows.Controls.Button]::ClickEvent)))
  Assert-Studio (([StudioBrightness.Preferences]::Load()).Scenes[0].Light -eq [StudioBrightness.Panel]::ToPercent($orig)) 'scene saved'
  Invoke-ControlButton 'SettingsTab'
  $w.FindName('Start').Text='21:15'
  Invoke-ControlButton 'SaveHours'
  Assert-Studio (([StudioBrightness.Preferences]::Load()).Start -eq 1275) 'hours saved'
  Invoke-ControlButton 'HomeTab'
  $didAudio=$false
  if($ExerciseHardware -and $mode -eq 0 -and $orig -gt 1500){
    $bar=$w.FindName('Bar')
    $target=[int]$bar.Value-1
    $bar.Value=$target
    Wait-ForUI 480
    Assert-Studio ([StudioBrightness.Panel]::Read() -eq [StudioBrightness.Panel]::ToRaw($target)) 'slider readback'
    Invoke-ControlButton 'Undo'
    Wait-ForUI 480
    Assert-Studio ([StudioBrightness.Panel]::Read() -eq $orig) 'exact brightness restored'
    if($sound.Level -gt 2){
      $slider=$w.FindName('Speaker')
      $didAudio=$true
      $slider.Value=$sound.Level-1
      Wait-ForUI 420
      Assert-Studio (([StudioBrightness.Audio]::Read($false)).Level -eq ($sound.Level-1)) 'speaker readback'
      $slider.Value=$sound.Level
      Wait-ForUI 420
      Assert-Studio (([StudioBrightness.Audio]::Read($false)).Level -eq $sound.Level) 'speaker restored'
    }
  }
  Assert-Studio (([StudioBrightness.Audio]::Read($true)).Level -eq $mic.Level) 'independent microphone'
  Assert-Studio ([StudioBrightness.Panel]::CurrentMode() -eq $mode) 'mode unchanged'
  # Exercise the actual countdown with an inert operation. No display modes change.
  $type=$main.GetType()
  $flags=[Reflection.BindingFlags]'NonPublic,Instance'
  $type.GetField('timer',$flags).GetValue($main).Stop()
  Wait-ForUI 200
  $script:result=0
  $begin=$type.GetMethod('BeginChange',$flags)
  $argsForPreview=[object[]]@('test',[Action]{$script:result=1},[Func[bool]]{$true},[Action]{$script:result=2})
  $begin.Invoke($main,$argsForPreview)
  Assert-Studio ($script:result -eq 1 -and $w.FindName('Overlay').IsVisible) 'preview active'
  $type.GetField('deadline',$flags).SetValue($main,[datetime]::UtcNow.AddMilliseconds(-250))
  Wait-ForUI 900
  Assert-Studio ($script:result -eq 2 -and !$w.FindName('Overlay').IsVisible) 'preview timeout rollback'
  $begin.Invoke($main,$argsForPreview)
  Invoke-ControlButton 'Accept'
  Assert-Studio ($script:result -eq 1 -and !$w.FindName('Overlay').IsVisible) 'preview accepted'
  $snap=[Activator]::CreateInstance($type.GetNestedType('Snapshot',[Reflection.BindingFlags]::NonPublic),$true)
  $type.GetMethod('Adopt',$flags).Invoke($main,[object[]]@($snap))
  Assert-Studio (!$w.FindName('Bar').IsEnabled -and !$w.FindName('ChooseMode').IsEnabled -and !$w.FindName('Speaker').IsEnabled) 'offline controls disabled'
} finally {
  $w.Close()
  if($ExerciseHardware){
    if($null -ne $target -and [StudioBrightness.Panel]::Read() -eq [StudioBrightness.Panel]::ToRaw($target)){[StudioBrightness.Panel]::Set($orig)}
    if($didAudio -and ([StudioBrightness.Audio]::Read($false)).Level -eq ($sound.Level-1)){[void][StudioBrightness.Audio]::Access($false,$sound.Id,$sound.Level,$null)}
  }
  if(Test-Path ([StudioBrightness.Preferences]::FileName)){[IO.File]::Delete([StudioBrightness.Preferences]::FileName)}
  if(Test-Path $testDir){[IO.Directory]::Delete($testDir,$false)}
}
"after test "+[StudioBrightness.Panel]::Read()+" speaker "+[StudioBrightness.Audio]::Read($false)
