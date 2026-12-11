#Requires -Version 5.1
<#
.SYNOPSIS
    Gemini Quota Monitor (WPF GUI)
    Zeigt alle aktuellen Modell-Auslastungen und Quota-Limits (5-Stunden- und Wochenlimits)
    wie in Antigravity "View Usage" in einem kompakten Fenster an und aktualisiert sich automatisch alle 30 Sekunden.
#>

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

# Konsole im Hintergrund ausblenden, damit nur das GUI-Fenster sichtbar ist
try {
    $consoleUtils = Add-Type -Name "ConsoleHider_$([Guid]::NewGuid().ToString('N'))" -MemberDefinition '
        [DllImport("Kernel32.dll")] public static extern IntPtr GetConsoleWindow();
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, Int32 nCmdShow);
    ' -PassThru
    $consolePtr = $consoleUtils::GetConsoleWindow()
    if ($consolePtr -ne [IntPtr]::Zero) {
        [void]$consoleUtils::ShowWindow($consolePtr, 0)
    }
} catch {}

[xml]$xaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Gemini Quota Monitor" Height="520" Width="430"
        MinHeight="450" MinWidth="380"
        WindowStartupLocation="CenterScreen"
        Background="#121214" Foreground="#ECECEC"
        FontFamily="Segoe UI, Tahoma, Arial" Topmost="True">
    <Window.Resources>
        <Style TargetType="ProgressBar">
            <Setter Property="Height" Value="8" />
            <Setter Property="BorderThickness" Value="0" />
            <Setter Property="Background" Value="#27272A" />
        </Style>
    </Window.Resources>
    
    <Grid Margin="16">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto"/> <!-- Header / Profile -->
            <RowDefinition Height="Auto"/> <!-- Status / Error banner -->
            <RowDefinition Height="*"/>    <!-- Quota Cards -->
            <RowDefinition Height="Auto"/> <!-- Footer / Controls -->
        </Grid.RowDefinitions>

        <!-- Header: Vertikal angeordnet gegen Ueberlappung -->
        <Border Grid.Row="0" Background="#1E1E24" CornerRadius="8" Padding="14,12" Margin="0,0,0,12" BorderBrush="#2D2D38" BorderThickness="1">
            <StackPanel>
                <!-- Name und Plan Badge -->
                <Grid>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="*"/>
                        <ColumnDefinition Width="Auto"/>
                    </Grid.ColumnDefinitions>
                    <TextBlock Name="TxtUserName" Text="Antigravity User" FontWeight="Bold" FontSize="15" Foreground="#FFFFFF" VerticalAlignment="Center"/>
                    <Border Grid.Column="1" Background="#2563EB" CornerRadius="4" Padding="7,2" VerticalAlignment="Center">
                        <TextBlock Name="TxtPlanBadge" Text="PRO" FontSize="11" Foreground="#FFFFFF" FontWeight="Bold"/>
                    </Border>
                </Grid>

                <!-- Email darunter -->
                <TextBlock Name="TxtEmail" Text="" FontSize="12" Foreground="#A1A1AA" Margin="0,3,0,10"/>

                <!-- Credits Pill darunter sauber platziert -->
                <Border Background="#282834" CornerRadius="6" Padding="9,5" BorderBrush="#383848" BorderThickness="1" HorizontalAlignment="Left">
                    <TextBlock Name="TxtCredits" Text="Credits: 500 Prompt / 100 Flow" FontSize="11" Foreground="#38BDF8" FontWeight="SemiBold"/>
                </Border>
            </StackPanel>
        </Border>

        <!-- Status Message Banner -->
        <Border Name="BannerStatus" Grid.Row="1" Background="#3B2607" CornerRadius="6" Padding="10,8" Margin="0,0,0,10" Visibility="Collapsed" BorderBrush="#713F12" BorderThickness="1">
            <TextBlock Name="TxtStatusBanner" Text="Verbindung zu Antigravity wird hergestellt..." FontSize="11" Foreground="#FDE047" TextWrapping="Wrap"/>
        </Border>

        <!-- Quota Cards List (Alle Usage-Gruppen) -->
        <ScrollViewer Grid.Row="2" VerticalScrollBarVisibility="Auto" Margin="0,0,0,10">
            <StackPanel Name="QuotaContainer">
                <!-- Dynamically loaded usage group cards -->
            </StackPanel>
        </ScrollViewer>

        <!-- Footer -->
        <Border Grid.Row="3" Background="#18181E" CornerRadius="8" Padding="12,10" BorderBrush="#282832" BorderThickness="1">
            <Grid>
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="Auto"/>
                    <ColumnDefinition Width="Auto"/>
                </Grid.ColumnDefinitions>
                
                <StackPanel Grid.Column="0" VerticalAlignment="Center">
                    <TextBlock Name="TxtLastUpdate" Text="Letztes Update: --:--:--" FontSize="11" Foreground="#71717A"/>
                    <TextBlock Name="TxtNextUpdate" Text="Nächstes Update in: 30s" FontSize="10" Foreground="#52525B" Margin="0,2,0,0"/>
                </StackPanel>

                <CheckBox Name="ChkTopmost" Grid.Column="1" Content="Immer oben" IsChecked="True" 
                          Foreground="#A1A1AA" VerticalAlignment="Center" Margin="0,0,12,0" FontSize="11" Cursor="Hand"/>

                <Button Name="BtnRefresh" Grid.Column="2" Content="Aktualisieren" Padding="10,5" 
                        Background="#2563EB" Foreground="#FFFFFF" BorderThickness="0" FontWeight="SemiBold" FontSize="11" Cursor="Hand">
                    <Button.Resources>
                        <Style TargetType="Border">
                            <Setter Property="CornerRadius" Value="4"/>
                        </Style>
                    </Button.Resources>
                </Button>
            </Grid>
        </Border>
    </Grid>
</Window>
"@

$reader = (New-Object System.Xml.XmlNodeReader $xaml)
$window = [System.Windows.Markup.XamlReader]::Load($reader)

# Element references
$txtUserName     = $window.FindName("TxtUserName")
$txtPlanBadge    = $window.FindName("TxtPlanBadge")
$txtEmail        = $window.FindName("TxtEmail")
$txtCredits      = $window.FindName("TxtCredits")
$bannerStatus    = $window.FindName("BannerStatus")
$txtStatusBanner = $window.FindName("TxtStatusBanner")
$quotaContainer  = $window.FindName("QuotaContainer")
$txtLastUpdate   = $window.FindName("TxtLastUpdate")
$txtNextUpdate   = $window.FindName("TxtNextUpdate")
$chkTopmost      = $window.FindName("ChkTopmost")
$btnRefresh      = $window.FindName("BtnRefresh")

$script:refreshIntervalSeconds = 30
$script:countdown = $script:refreshIntervalSeconds

# Topmost toggle
$chkTopmost.Add_Checked({ $window.Topmost = $true })
$chkTopmost.Add_Unchecked({ $window.Topmost = $false })

function Get-AntigravityData {
    try {
        $procs = @(Get-Process -Name "language_server" -ErrorAction SilentlyContinue)
        if ($procs.Count -eq 0) {
            $procs = @(Get-Process -Name "language_server_windows_x64" -ErrorAction SilentlyContinue)
        }
        if ($procs.Count -eq 0) {
            return @{ Success = $false; Message = "Antigravity language_server laeuft aktuell nicht." }
        }

        $runningPids = @($procs | ForEach-Object { [int]$_.Id } | Select-Object -Unique)
        $csrf = $null
        $httpPort = $null

        # 1. Primaer: Daemon-Discovery-Dateien unter ~/.gemini/antigravity/daemon/*.json
        $daemonDir = Join-Path $env:USERPROFILE ".gemini\antigravity\daemon"
        if (Test-Path $daemonDir) {
            $daemonFiles = Get-ChildItem -Path $daemonDir -Filter "*.json" -ErrorAction SilentlyContinue | Sort-Object LastWriteTimeUtc -Descending
            foreach ($file in $daemonFiles) {
                try {
                    $meta = Get-Content -Path $file.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
                    if ($meta -and $meta.pid -and ($runningPids -contains [int]$meta.pid) -and -not [string]::IsNullOrWhiteSpace($meta.csrfToken)) {
                        $candidatePort = if ($meta.httpPort) { [int]$meta.httpPort } else { $null }
                        if ($candidatePort) {
                            try {
                                $check = Invoke-WebRequest -Uri "http://127.0.0.1:$candidatePort/" -UseBasicParsing -TimeoutSec 1 -ErrorAction Stop
                                if ($check.StatusCode -eq 200) {
                                    $httpPort = $candidatePort
                                    $csrf = $meta.csrfToken.Trim()
                                    break
                                }
                            } catch {}
                        }
                        $portsForPid = Get-NetTCPConnection -OwningProcess ([int]$meta.pid) -State Listen -ErrorAction SilentlyContinue | Select-Object -ExpandProperty LocalPort
                        foreach ($p in $portsForPid) {
                            try {
                                $check = Invoke-WebRequest -Uri "http://127.0.0.1:$p/" -UseBasicParsing -TimeoutSec 1 -ErrorAction Stop
                                if ($check.StatusCode -eq 200) {
                                    $httpPort = $p
                                    $csrf = $meta.csrfToken.Trim()
                                    break
                                }
                            } catch {}
                        }
                        if ($httpPort -and $csrf) { break }
                    }
                } catch {}
            }
        }

        # 2. Fallback: Kommandozeilen-Parameter (--csrf_token)
        if (-not $httpPort -or -not $csrf) {
            foreach ($procId in $runningPids) {
                $cimProc = Get-CimInstance Win32_Process -Filter "ProcessId = $procId" -ErrorAction SilentlyContinue | Select-Object -First 1
                if ($cimProc -and $cimProc.CommandLine -match '--csrf_token\s+([a-f0-9-]+)') {
                    $candidateCsrf = $matches[1]
                    $ports = Get-NetTCPConnection -OwningProcess $procId -State Listen -ErrorAction SilentlyContinue | Select-Object -ExpandProperty LocalPort
                    foreach ($p in $ports) {
                        try {
                            $check = Invoke-WebRequest -Uri "http://127.0.0.1:$p/" -UseBasicParsing -TimeoutSec 1 -ErrorAction Stop
                            if ($check.StatusCode -eq 200) {
                                $httpPort = $p
                                $csrf = $candidateCsrf
                                break
                            }
                        } catch {}
                    }
                    if ($httpPort -and $csrf) { break }
                }
            }
        }

        if (-not $httpPort -or -not $csrf) {
            return @{ Success = $false; Message = "Kein aktiver Antigravity HTTP-Port oder CSRF-Token gefunden." }
        }

        $headers = @{ "x-codeium-csrf-token" = $csrf }

        # 1. UserStatus abrufen
        $urlStatus = "http://127.0.0.1:$httpPort/exa.language_server_pb.LanguageServerService/GetUserStatus"
        $resStatus = Invoke-RestMethod -Uri $urlStatus -Method Post -Body '{}' -ContentType 'application/json' -Headers $headers -TimeoutSec 4

        # 2. RetrieveUserQuotaSummary abrufen (fuer Wochen- und 5h-Limit)
        $quotaSummary = $null
        try {
            $urlQuota = "http://127.0.0.1:$httpPort/exa.language_server_pb.LanguageServerService/RetrieveUserQuotaSummary"
            $resQuota = Invoke-RestMethod -Uri $urlQuota -Method Post -Body '{}' -ContentType 'application/json' -Headers $headers -TimeoutSec 4
            $quotaSummary = $resQuota.response
        } catch {}

        return @{
            Success      = $true
            UserStatus   = $resStatus.userStatus
            QuotaSummary = $quotaSummary
        }
    } catch {
        return @{ Success = $false; Message = "Fehler beim Abruf: $($_.Exception.Message)" }
    }
}

function Format-Reset-Weekly ($utcStr, $now) {
    if (-not $utcStr) { return "Reset: Nicht verfuegbar" }
    try {
        $dt = [DateTimeOffset]::Parse($utcStr).ToLocalTime().DateTime
        $diff = $dt - $now
        if ($diff.TotalSeconds -gt 0) {
            $days = [math]::Floor($diff.TotalDays)
            $hours = $diff.Hours
            $mins = $diff.Minutes
            $timeRemaining = if ($days -gt 1) { "in $days Tagen $hours Std." }
                             elseif ($days -eq 1) { "in 1 Tag $hours Std." }
                             elseif ($hours -gt 0) { "in $hours Std. $mins Min." }
                             else { "in $mins Min." }
            $dateStr = $dt.ToString("ddd, dd.MM. 'um' HH:mm 'Uhr'", [System.Globalization.CultureInfo]::GetCultureInfo("de-DE"))
            return "Reset am $dateStr ($timeRemaining)"
        } else {
            return "Reset faellig (wird erneuert)"
        }
    } catch {
        return "Reset: $utcStr"
    }
}

function Format-Reset-Short ($utcStr, $now) {
    if (-not $utcStr) { return "Reset: Nicht verfuegbar" }
    try {
        $dt = [DateTimeOffset]::Parse($utcStr).ToLocalTime().DateTime
        $diff = $dt - $now
        if ($diff.TotalSeconds -gt 0) {
            $hours = [math]::Floor($diff.TotalHours)
            $mins = $diff.Minutes
            $timeRemaining = if ($hours -gt 0) { "in ${hours}h ${mins}m" } else { "in ${mins}m" }
            return "Reset um $($dt.ToString('HH:mm')) Uhr ($timeRemaining)"
        } else {
            return "Reset faellig (wird erneuert)"
        }
    } catch {
        return "Reset: $utcStr"
    }
}

function New-LimitBlock ($titleText, $pct, $resetText) {
    $block = New-Object System.Windows.Controls.StackPanel

    $colorHex = if ($pct -ge 50) { "#10B981" }
                elseif ($pct -ge 20) { "#F59E0B" }
                else { "#EF4444" }

    $grid = New-Object System.Windows.Controls.Grid
    $col1 = New-Object System.Windows.Controls.ColumnDefinition; $col1.Width = New-Object System.Windows.GridLength(1, [System.Windows.GridUnitType]::Star)
    $col2 = New-Object System.Windows.Controls.ColumnDefinition; $col2.Width = [System.Windows.GridLength]::Auto
    [void]$grid.ColumnDefinitions.Add($col1)
    [void]$grid.ColumnDefinitions.Add($col2)

    $lblTitle = New-Object System.Windows.Controls.TextBlock
    $lblTitle.Text = $titleText
    $lblTitle.FontWeight = [System.Windows.FontWeights]::SemiBold
    $lblTitle.FontSize = 13
    $lblTitle.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#E4E4E7")
    [System.Windows.Controls.Grid]::SetColumn($lblTitle, 0)
    [void]$grid.Children.Add($lblTitle)

    $lblPct = New-Object System.Windows.Controls.TextBlock
    $lblPct.Text = "$pct% verbleibend"
    $lblPct.FontWeight = [System.Windows.FontWeights]::Bold
    $lblPct.FontSize = 13
    $lblPct.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString($colorHex)
    [System.Windows.Controls.Grid]::SetColumn($lblPct, 1)
    [void]$grid.Children.Add($lblPct)

    [void]$block.Children.Add($grid)

    $pb = New-Object System.Windows.Controls.ProgressBar
    $pb.Value = $pct
    $pb.Maximum = 100
    $pb.Height = 8
    $pb.Margin = New-Object System.Windows.Thickness(0, 7, 0, 5)
    $pb.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString($colorHex)
    $pb.Background = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#2E2E38")
    [void]$block.Children.Add($pb)

    if ($resetText) {
        $lblReset = New-Object System.Windows.Controls.TextBlock
        $lblReset.Text = $resetText
        $lblReset.FontSize = 11
        $lblReset.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#A1A1AA")
        [void]$block.Children.Add($lblReset)
    }

    return $block
}

function Update-QuotaView {
    $result = Get-AntigravityData
    $now = Get-Date
    $txtLastUpdate.Text = "Letztes Update: $($now.ToString('HH:mm:ss'))"
    $script:countdown = $script:refreshIntervalSeconds

    if (-not $result.Success) {
        $bannerStatus.Visibility = [System.Windows.Visibility]::Visible
        $txtStatusBanner.Text = $result.Message
        return
    }

    $bannerStatus.Visibility = [System.Windows.Visibility]::Collapsed
    $user = $result.UserStatus
    $quotaSummary = $result.QuotaSummary

    # Update User, Plan & Email
    $name = if ($user.name) { $user.name } else { "Antigravity User" }
    $txtUserName.Text = "$name"
    
    $tier = if ($user.planStatus.planInfo.planName) { $user.planStatus.planInfo.planName.ToUpper() } else { "PRO" }
    $txtPlanBadge.Text = "$tier"

    $email = if ($user.email) { $user.email } else { "" }
    $txtEmail.Text = "$email"

    $pCred = if ($user.planStatus.availablePromptCredits -ne $null) { $user.planStatus.availablePromptCredits } else { 0 }
    $fCred = if ($user.planStatus.availableFlowCredits -ne $null) { $user.planStatus.availableFlowCredits } else { 0 }
    $txtCredits.Text = "Credits: $pCred Prompt / $fCred Flow"

    # Rebuild Cards (Alle Usage-Gruppen aus View Usage)
    $quotaContainer.Children.Clear()

    $groupsToRender = @()
    if ($quotaSummary -and $quotaSummary.groups -and $quotaSummary.groups.Count -gt 0) {
        $groupsToRender = @($quotaSummary.groups)
    } else {
        # Fallback auf clientModelConfigs, falls QuotaSummary nicht verfuegbar war
        $allConfigs = $user.cascadeModelConfigData.clientModelConfigs
        if ($allConfigs) {
            $geminiConfigs = @($allConfigs | Where-Object { $_.label -like "*Gemini*" -and $_.quotaInfo })
            if ($geminiConfigs.Count -gt 0) {
                $groupsToRender += [PSCustomObject]@{
                    displayName = "Gemini Models"
                    description = ""
                    buckets     = @(
                        [PSCustomObject]@{
                            bucketId          = "fallback-5h"
                            displayName       = "Five Hour Limit Remaining"
                            window            = "5h"
                            remainingFraction = $geminiConfigs[0].quotaInfo.remainingFraction
                            resetTime         = $geminiConfigs[0].quotaInfo.resetTime
                        }
                    )
                }
            }
            $thirdPartyConfigs = @($allConfigs | Where-Object { ($_.label -like "*Claude*" -or $_.label -like "*GPT*") -and $_.quotaInfo })
            if ($thirdPartyConfigs.Count -gt 0) {
                $groupsToRender += [PSCustomObject]@{
                    displayName = "Claude and GPT models"
                    description = ""
                    buckets     = @(
                        [PSCustomObject]@{
                            bucketId          = "fallback-3p-5h"
                            displayName       = "Five Hour Limit Remaining"
                            window            = "5h"
                            remainingFraction = $thirdPartyConfigs[0].quotaInfo.remainingFraction
                            resetTime         = $thirdPartyConfigs[0].quotaInfo.resetTime
                        }
                    )
                }
            }
        }
    }

    if ($groupsToRender.Count -eq 0) {
        $lblNone = New-Object System.Windows.Controls.TextBlock
        $lblNone.Text = "Keine Nutzungsdaten verfuegbar."
        $lblNone.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#A1A1AA")
        [void]$quotaContainer.Children.Add($lblNone)
        return
    }

    foreach ($group in $groupsToRender) {
        if (-not $group.buckets -or $group.buckets.Count -eq 0) { continue }

        # Sortiere Buckets: 5h zuerst, dann weekly, danach weitere
        $sortedBuckets = @($group.buckets | Sort-Object {
            if ($_.window -eq '5h' -or $_.bucketId -like '*-5h') { 0 }
            elseif ($_.window -eq 'weekly' -or $_.bucketId -like '*-weekly') { 1 }
            else { 2 }
        })

        $border = New-Object System.Windows.Controls.Border
        $border.Background = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#1E1E24")
        $border.BorderBrush = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#2D2D38")
        $border.BorderThickness = New-Object System.Windows.Thickness(1)
        $border.CornerRadius = New-Object System.Windows.CornerRadius(8)
        $border.Padding = New-Object System.Windows.Thickness(14)
        $border.Margin = New-Object System.Windows.Thickness(0, 0, 0, 10)

        $cardStack = New-Object System.Windows.Controls.StackPanel

        $lblHeader = New-Object System.Windows.Controls.TextBlock
        $lblHeader.Text = if ($group.displayName) { $group.displayName } else { "Usage" }
        $lblHeader.FontWeight = [System.Windows.FontWeights]::Bold
        $lblHeader.FontSize = 14
        $lblHeader.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#FFFFFF")
        [void]$cardStack.Children.Add($lblHeader)

        if ($group.description) {
            $lblSub = New-Object System.Windows.Controls.TextBlock
            $lblSub.Text = $group.description
            $lblSub.FontSize = 10.5
            $lblSub.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#71717A")
            $lblSub.TextWrapping = [System.Windows.TextWrapping]::Wrap
            $lblSub.Margin = New-Object System.Windows.Thickness(0, 3, 0, 12)
            [void]$cardStack.Children.Add($lblSub)
        } else {
            $lblHeader.Margin = New-Object System.Windows.Thickness(0, 0, 0, 10)
        }

        for ($i = 0; $i -lt $sortedBuckets.Count; $i++) {
            $b = $sortedBuckets[$i]
            if ($i -gt 0) {
                $sep = New-Object System.Windows.Controls.Border
                $sep.Height = 1
                $sep.Background = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#282834")
                $sep.Margin = New-Object System.Windows.Thickness(0, 12, 0, 12)
                [void]$cardStack.Children.Add($sep)
            }

            $isWeekly = ($b.window -eq 'weekly' -or $b.bucketId -like '*-weekly')
            $titleText = if ($b.displayName) { $b.displayName } elseif ($isWeekly) { "Weekly Limit Remaining" } else { "Five Hour Limit Remaining" }
            $pctVal = if ($b.remainingFraction -ne $null) { [math]::Round([double]$b.remainingFraction * 100, 1) } else { 0 }
            $resetText = if ($isWeekly) { Format-Reset-Weekly $b.resetTime $now } else { Format-Reset-Short $b.resetTime $now }

            $block = New-LimitBlock $titleText $pctVal $resetText
            [void]$cardStack.Children.Add($block)
        }

        $border.Child = $cardStack
        [void]$quotaContainer.Children.Add($border)
    }
}

# Refresh button handler
$btnRefresh.Add_Click({
    Update-QuotaView
})

# Initial Update
Update-QuotaView

# Countdown / Refresh Timer (runs every second to update countdown, refreshes data every 30s)
$timer = New-Object System.Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromSeconds(1)
$timer.Add_Tick({
    $script:countdown--
    if ($script:countdown -le 0) {
        Update-QuotaView
    } else {
        $txtNextUpdate.Text = "Naechstes Update in: $($script:countdown)s"
    }
})
$timer.Start()

$window.Add_Closed({
    $timer.Stop()
})

# Show Dialog
$window.ShowDialog() | Out-Null
