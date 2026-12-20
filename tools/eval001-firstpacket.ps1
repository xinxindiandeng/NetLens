# EVAL-001 短连接首包命中率基线（docs/立项-EVAL-001-延迟判定与回溯重归属.md §5）
# 用法（管理员会话）：pwsh -File tools/eval001-firstpacket.ps1
#   -Requests 25 -Port 18082 -Iface 10 -Duration 20
# 判定口径：
#   首包命中 = 抓到的“客户端 SYN”（tcp.flags.syn=1、ack=0、目的端口=Port）条数
#   首包命中率 = 命中 SYN 数 / 服务端实际完成的请求数（python http.server 访问日志行数）
# 依赖：netlens.exe（先 dotnet build src/NetLens.Cli -c Release）、python、tshark
param(
  [int]$Requests = 25,
  [int]$Port = 18082,
  [string]$Iface = '10',
  [int]$Duration = 20,
  [int]$GapMs = 60,
  [string]$Cli = 'artifacts/bin/NetLens.Cli/release/netlens.exe',
  [string]$TShark = 'D:\Wireshark\tshark.exe'
)

$ErrorActionPreference = 'Stop'
$work = Join-Path $PSScriptRoot '..' '.tmp' 'eval001' | Resolve-Path -ErrorAction SilentlyContinue
if (-not $work) { $work = New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot '..' '.tmp' 'eval001') }
$work = (Resolve-Path $work).Path
$pcap = Join-Path $work 'capture.pcap'
$capLog = Join-Path $work 'capture.out.txt'
$capErr = Join-Path $work 'capture.err.txt'
$srvLog = Join-Path $work 'server.log'
Remove-Item $pcap, $capLog, $capErr, $srvLog -ErrorAction SilentlyContinue

if (-not (Test-Path $Cli)) { throw "找不到 CLI：$Cli（先 dotnet build src/NetLens.Cli -c Release）" }
if (-not (Test-Path $TShark)) { throw "找不到 tshark：$TShark" }
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
  [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { Write-Warning '当前不是管理员会话：ETW 归属不可用，结果只能代表降级场景（ATR-2001）' }

# 1) 本地静态服务（每个请求都是连接即关的短连接）
$srv = Start-Process python -ArgumentList '-m','http.server',"$Port",'--bind','127.0.0.1' `
  -RedirectStandardOutput $srvLog -RedirectStandardError "$srvLog.err" -PassThru -WindowStyle Hidden
Start-Sleep -Milliseconds 800

# 2) 启动抓包（--app 定向 + 落 pcap，便于用 tshark 数 SYN）
$cap = Start-Process $Cli -ArgumentList 'capture','--iface',"$Iface",'--app','curl.exe',
  '--duration',"$Duration",'--quiet','--output',$pcap `
  -RedirectStandardOutput $capLog -RedirectStandardError $capErr -PassThru -WindowStyle Hidden
Start-Sleep -Seconds 2

# 3) 顺序发短请求（串行，确保每条都是独立短连接）
$sw = [Diagnostics.Stopwatch]::StartNew()
for ($i = 1; $i -le $Requests; $i++) {
  & curl.exe -s -o NUL --noproxy '*' "http://127.0.0.1:$Port/" | Out-Null
  if ($GapMs -gt 0) { Start-Sleep -Milliseconds $GapMs }
}
$sw.Stop()

$cap.WaitForExit()
Stop-Process -Id $srv.Id -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300

# 4) 统计
$served = @()
if (Test-Path "$srvLog.err") { $served = Select-String -Path "$srvLog.err" -Pattern '"GET / HTTP/1.1"' }
$conns = $served.Count
$synPorts = @()
if (Test-Path $pcap) {
  # 回环包带 4 字节 AF 头（DLT_NULL），导出侧已按首包链路类型写 IDB，tshark 可直接解析
  $synPorts = & $TShark -r $pcap -Y "tcp.flags.syn==1 && tcp.flags.ack==0 && tcp.dstport==$Port" -T fields -e tcp.srcport 2>$null |
    Where-Object { $_ } | Sort-Object -Unique
  $allPorts = & $TShark -r $pcap -Y "tcp.dstport==$Port" -T fields -e tcp.srcport 2>$null |
    Where-Object { $_ } | Sort-Object -Unique
  $frameCount = (& $TShark -r $pcap -T fields -e frame.number 2>$null | Measure-Object).Count
} else { $allPorts = @(); $frameCount = 0 }

$hit = @($synPorts).Count
$rate = if ($conns -gt 0) { [math]::Round(100.0 * $hit / $conns, 1) } else { 0 }
$flowCovered = @($allPorts).Count

Write-Host ''
Write-Host '=== EVAL-001 基线（到达当刻判定 / ETW 窗口 500ms）==='
Write-Host ("服务端完成请求（连接数） : {0}" -f $conns)
Write-Host ("抓到首包 SYN 的连接       : {0}" -f $hit)
Write-Host ("有任意包被抓到的连接       : {0}" -f $flowCovered)
Write-Host ("首包命中率                : {0}%" -f $rate)
Write-Host ("pcap 帧数 / 请求耗时       : {0} / {1:N1}s" -f $frameCount, $sw.Elapsed.TotalSeconds)
Write-Host ("工作目录                  : {0}" -f $work)

if ($frameCount -eq 0) {
  Write-Host '--- 抓包 stderr ---'
  Get-Content $capErr -ErrorAction SilentlyContinue | Select-Object -Last 15
  Write-Host '未抓到任何包：确认 --iface 为回环接口（Npcap 索引），或改用 `netlens capture --iface <n>` 试跑一次。'
  exit 2
}
