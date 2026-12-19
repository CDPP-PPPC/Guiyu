param([Parameter(Mandatory=$true)][string]$Stage)
$ErrorActionPreference='Stop'
$folder=Join-Path $PWD "04测试\隔离\$Stage"
if($Stage -notmatch '^[A-Za-z0-9]+$' -or -not (Test-Path -LiteralPath "$folder\归屿.exe")){throw "Bad stage"}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$proc=Start-Process -FilePath "$folder\归屿.exe" -WorkingDirectory $PWD -PassThru -WindowStyle Hidden
"Started $($proc.Id) $folder"
function Find-IsolatedWindow($title) {
    for($i=0;$i -lt 80;$i++){
        if($proc.HasExited){throw "Exited at $title $($proc.ExitCode)"}
        $cond=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$proc.Id)
        $all=[System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$cond)
        foreach($w in $all){
            if($i -eq 5){"$($w.Current.Name)"|Out-Host}
            if($w.Current.Name -like $title){return $w}
            $windows=$w.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Window))
            foreach($child in $windows){if($i -eq 5){"child $($child.Current.Name)"|Out-Host};if($child.Current.Name -like $title){return $child}}
        }
        Start-Sleep -Milliseconds 200
    }
    throw "Window unavailable $title, $($proc.MainWindowTitle)"
}
function Find-IsolatedAction($window,$id) {
    for($i=0;$i -lt 60;$i++){
        $cond=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$id)
        $node=$window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$cond)
        if($node -and $node.Current.IsEnabled){return $node}
        Start-Sleep -Milliseconds 200
    }
    throw "Button unavailable $id"
}
function Close-IsolatedWindow($window) { $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }
try{
    $main=Find-IsolatedWindow '*本地文件管理*'
    "EXE $($proc.Id) $($main.Current.Name)"
    $action=Find-IsolatedAction $main 'DemoStart'
    $action.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $demo=Find-IsolatedWindow '*独立样例*'
    $folderButton=Find-IsolatedAction $demo 'MakeFolder'
    $tab=Find-IsolatedAction $demo 'Page0'
    $tab.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $once=Find-IsolatedAction $demo 'OneButton'
    "SAMPLE $($demo.Current.Name) / $($once.Current.Name) enabled"
    $sample=Get-ChildItem -LiteralPath "$folder\本地数据\样例" -Directory | Sort-Object CreationTime -Descending | Select-Object -First 1
    $files=Get-ChildItem -LiteralPath "$($sample.FullName)\收件箱" -File -Force
    if($files.Count -ne 8){throw "Unexpected sample"}
    $before=($files|Get-FileHash).Hash -join ','
    Close-IsolatedWindow $demo
    Start-Sleep -Milliseconds 500
    Close-IsolatedWindow $main
    if(!$proc.WaitForExit(7000)){throw 'Close timed out'}
    $after=(Get-ChildItem -LiteralPath "$($sample.FullName)\收件箱" -File -Force|Get-FileHash).Hash -join ','
    if($before -ne $after -or $proc.ExitCode -ne 0 -or (Test-Path -LiteralPath "$($sample.FullName)\分类\学习")){throw 'T01 failed'}
    "PASS T01 real EXE preview and exit. 8 original hashes intact, no new target, exit code 0"
}finally{
    if(!$proc.HasExited){$null=$proc.CloseMainWindow()}
}

