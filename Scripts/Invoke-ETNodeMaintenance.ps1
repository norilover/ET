#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Namespace,
    [Parameter(Mandatory)][string]$Pod,
    [Parameter(Mandatory)][string[]]$ReplacementPod,
    [Parameter(Mandatory)][ValidateSet('Evict','ScaleDown')][string]$Action,
    [string]$Container = 'et',
    [ValidateRange(10,86400)][int]$TimeoutSeconds = 900
)
$ErrorActionPreference = 'Stop'
$lockName = 'et-node-maintenance'
$holder = [guid]::NewGuid().ToString('N')
$kubectlContext = (& kubectl config current-context)
if ($LASTEXITCODE -ne 0 -or !$kubectlContext) { throw '无法确定 Kubernetes 上下文' }
$endpoint = @('--context', $kubectlContext, '--namespace', $Namespace, '--request-timeout=12s')

function Invoke-Kube([string[]]$Arguments, [string]$Body) {
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = 'kubectl'
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardInput = $true
    $start.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    foreach ($value in ($endpoint + $Arguments)) { $start.ArgumentList.Add($value) }
    $proc = [Diagnostics.Process]::Start($start)
    try {
        $outputTask = $proc.StandardOutput.ReadToEndAsync()
        if ($PSBoundParameters.ContainsKey('Body')) { $proc.StandardInput.WriteLine($Body) }
        $proc.StandardInput.Close()
        $proc.WaitForExit()
        if ($proc.ExitCode -ne 0) { throw "kubectl 失败：$($Arguments[0]) $($Arguments[1])" }
        return $outputTask.GetAwaiter().GetResult().TrimEnd()
    } finally { $proc.Dispose() }
}

function Read-Kube([string]$Kind, [string]$Name) {
    (Invoke-Kube @('get', $Kind, $Name, '-o', 'json')) | ConvertFrom-Json
}

function Set-LockHolder([string]$Previous, [string]$Next) {
    $patch = @(@{op='test'; path='/data/holder'; value=$Previous},
               @{op='replace'; path='/data/holder'; value=$Next}) | ConvertTo-Json -Compress
    $null = Invoke-Kube @('patch','configmap',$lockName,'--type=json','-p',$patch)
}

function Read-Snapshot([string]$Name) {
    $kubePod = Read-Kube pod $Name
    $owner = @($kubePod.metadata.ownerReferences | Where-Object controller)
    $state = @($kubePod.status.containerStatuses | Where-Object name -eq $Container)
    if ($kubePod.metadata.deletionTimestamp -or !$kubePod.spec.nodeName -or $state.Count -ne 1 -or
        !$state[0].state.running -or $owner.Count -ne 1 -or $owner[0].kind -ne 'StatefulSet') {
        throw "$Name 需要是尚未终止、由 StatefulSet 管理的运行中容器"
    }
    $read = 'set -eu; test "$ET_POD_UID" = "$1"; cd "$ET_MAINTENANCE_DIR"; cat inventory.xml; if test -e drain; then echo "<requested/>"; fi; for f in *.status; do test -f "$f" && cat "$f"; done'
    $content = Invoke-Kube @('exec',$Name,'-c',$Container,'--','sh','-c',$read,'et',[string]$kubePod.metadata.uid)
    [xml]$xml = "<snapshot>$content</snapshot>"
    $manifest = $xml.SelectSingleNode('/snapshot/inventory')
    if (!$manifest -or $manifest.GetAttribute('complete') -cne 'true' -or $manifest.GetAttribute('pod') -cne $kubePod.metadata.uid) {
        throw "$Name 尚未完成本次启动的场景清点"
    }
    $boot = $manifest.GetAttribute('process')
    if (!$boot) { throw "$Name 缺少启动标识" }
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $records = foreach ($scene in $manifest.SelectNodes('scene')) {
        $role = $scene.GetAttribute('role')
        if ($role -cnotin @('gate','host','allocator','router','routermanager')) {
            throw "$Name 含有尚未实现排空协议的角色 $role"
        }
        $matchesForScene = @($xml.SelectNodes('/snapshot/status') | Where-Object {
            $_.GetAttribute('process') -ceq $boot -and $_.GetAttribute('role') -ceq $role -and
            $_.GetAttribute('zone') -ceq $scene.GetAttribute('zone') -and $_.GetAttribute('scene') -ceq $scene.GetAttribute('name')
        })
        if ($matchesForScene.Count -ne 1) { throw "$Name/$role 缺少本次启动的场景状态" }
        $row = $matchesForScene[0]
        $age = $now - [long]$row.GetAttribute('time')
        if ($age -lt -5000 -or $age -gt 20000 -or !$row.GetAttribute('boot')) { throw "$Name/$role 心跳已失效或时钟不同步" }
        $free = [int]$row.GetAttribute('free')
        $active = [int]$row.GetAttribute('active')
        $pending = [int]$row.GetAttribute('pending')
        if ([Math]::Min($free,[Math]::Min($active,$pending)) -lt 0) { throw "$Name/$role 状态计数无效" }
        [pscustomobject]@{ Role=$role; Zone=$scene.GetAttribute('zone'); Scene=$scene.GetAttribute('name')
            Ready=$row.GetAttribute('ready') -ceq 'true'; Draining=$row.GetAttribute('draining') -ceq 'true'
            Token=$row.GetAttribute('drainId'); Free=$free; Active=$active; Pending=$pending
            Types=@($row.GetAttribute('capabilities').Split(',', [StringSplitOptions]::RemoveEmptyEntries) | Sort-Object -Unique) }
    }
    if (!@($records).Count) { throw "$Name 没有可维护的业务场景" }
    [pscustomobject]@{ Name=$Name; Uid=$kubePod.metadata.uid; Worker=$kubePod.spec.nodeName; Owner=$owner[0]
        KubeReady=(@($kubePod.status.conditions | Where-Object { $_.type -ceq 'Ready' -and $_.status -ceq 'True' }).Count -eq 1)
        Marked=($null -ne $xml.SelectSingleNode('/snapshot/requested')); Boot=$boot; Restarts=$state[0].restartCount; Records=@($records); ResourceVersion=$kubePod.metadata.resourceVersion }
}

function Assert-Capacity($Source) {
    $peers = foreach ($name in $ReplacementPod) {
        $peer = Read-Snapshot $name
        if ($peer.Worker -eq $Source.Worker -or $peer.Owner.uid -cne $Source.Owner.uid) {
            throw "$name 必须在其他 Worker 上，且属于同一 StatefulSet"
        }
        if (!$peer.KubeReady -or $peer.Marked) { throw "$name 尚未就绪或已经被标记排空" }
        $null = Invoke-Kube @('exec',$name,'-c',$Container,'--','/bin/sh','/opt/et/et-readiness.sh')
        $peer.Records | Where-Object { $_.Ready -and !$_.Draining }
    }
    # 每个替代场景只计一次；宿主至少应覆盖来源场景可以创建的全部地图类型。
    $available = @($peers | ForEach-Object { [pscustomobject]@{ Record=$_; Left=[long]$_.Free } })
    foreach ($scene in ($Source.Records | Sort-Object { $_.Types.Count } -Descending)) {
        $need = if ($scene.Role -in 'gate','host') { [Math]::Max(1L, [long]$scene.Active + $scene.Pending) } else { 1L }
        foreach ($pool in $available) {
            $r = $pool.Record
            if ($r.Role -cne $scene.Role -or $r.Zone -cne $scene.Zone -or @($scene.Types | Where-Object { $_ -cnotin $r.Types }).Count) { continue }
            $take = [Math]::Min($pool.Left, $need)
            $pool.Left -= $take
            $need -= $take
            if ($need -eq 0) { break }
        }
        if ($need -gt 0) { throw "$($scene.Scene) 的替代容量不足，还缺 $need" }
    }
}

if ($ReplacementPod -contains $Pod -or @($ReplacementPod | Sort-Object -Unique).Count -ne $ReplacementPod.Count) {
    throw '目标 Pod 与各个替代 Pod 必须不同'
}
$lock = Invoke-Kube @('get','configmap',$lockName,'--ignore-not-found','-o','name')
if (!$lock) {
    $null = Invoke-Kube @('create','configmap',$lockName,"--from-literal=holder=$holder")
} else { Set-LockHolder '' $holder }
try {
    $original = Read-Snapshot $Pod
    $controller = Read-Kube statefulset $original.Owner.name
    if ($controller.metadata.uid -cne $original.Owner.uid -or $controller.spec.updateStrategy.type -cne 'OnDelete') {
        throw '维护入口要求 StatefulSet 使用 OnDelete，由排空流程决定删除时刻'
    }
    $replicas = [int]$controller.spec.replicas
    $lastOrdinal = [int]$controller.spec.ordinals.start + $replicas - 1
    if ($Action -eq 'ScaleDown' -and ($replicas -lt 2 -or $Pod -cne "$($original.Owner.name)-$lastOrdinal")) {
        throw '缩容只允许移除当前 StatefulSet 的最高序号副本，且必须保留替代副本'
    }
    Assert-Capacity $original
    $token = "$($original.Uid).$($original.Boot)"
    $mark = 'set -eu; test "$ET_POD_UID" = "$1"; cd "$ET_MAINTENANCE_DIR"; grep -Fq "process=\"$2\"" inventory.xml; if test -f drain; then test "$(cat drain)" = "$3"; else printf "%s\n" "$3" > "drain.$3.tmp"; mv "drain.$3.tmp" drain; fi'
    $null = Invoke-Kube @('exec',$Pod,'-c',$Container,'--','sh','-c',$mark,'et',$original.Uid,$original.Boot,$token)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $current = Read-Snapshot $Pod
        if ($current.Uid -cne $original.Uid -or $current.Boot -cne $original.Boot -or $current.Restarts -ne $original.Restarts) {
            throw '排空期间实例发生变化，已暂停'
        }
        $remaining = @($current.Records | Where-Object { !$_.Draining -or $_.Token -cne $token -or $_.Active -ne 0 -or $_.Pending -ne 0 })
        if (!$remaining.Count) { break }
        $summary = ($remaining | ForEach-Object { "$($_.Scene) active=$($_.Active) pending=$($_.Pending) draining=$($_.Draining)" }) -join ', '
        if ($timer.Elapsed.TotalSeconds -ge $TimeoutSeconds) { throw "排空超时，保留旧 Pod。剩余工作 $summary" }
        Write-Host "等待 $summary"
        Start-Sleep -Seconds 2
    } while ($true)
    Assert-Capacity $current
    if ($Action -eq 'Evict') {
        $body = @{ apiVersion='policy/v1'; kind='Eviction'; metadata=@{name=$Pod; namespace=$Namespace}
            deleteOptions=@{preconditions=@{uid=$current.Uid; resourceVersion=$current.ResourceVersion}} } | ConvertTo-Json -Depth 5 -Compress
        $null = Invoke-Kube @('create','--raw',"/api/v1/namespaces/$Namespace/pods/$Pod/eviction",'-f','-') $body
    } else {
        $latest = Read-Kube statefulset $original.Owner.name
        if ($latest.metadata.generation -ne $controller.metadata.generation) { throw '排空期间 StatefulSet 配置发生变化，已暂停' }
        $patch = @(@{op='test';path='/metadata/uid';value=$original.Owner.uid},
                   @{op='test';path='/metadata/resourceVersion';value=$latest.metadata.resourceVersion},
                   @{op='test';path='/spec/replicas';value=$replicas},
                   @{op='replace';path='/spec/replicas';value=($replicas - 1)}) | ConvertTo-Json -Compress
        $null = Invoke-Kube @('patch','statefulset',$original.Owner.name,'--type=json','-p',$patch)
    }
    $deletion = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        $observed = Invoke-Kube @('get','pod',$Pod,'--ignore-not-found','-o','jsonpath={.metadata.uid}')
        if (!$observed -or $observed -cne $original.Uid) { break }
        if ($deletion.Elapsed.TotalSeconds -ge $TimeoutSeconds) {
            throw "Kubernetes 已接受 $Action，旧实例 $Pod 仍在终止；请按 UID $($original.Uid) 查询"
        }
        Start-Sleep -Seconds 2
    }
    Write-Host "旧实例 $Pod 已排空并退出。"
} finally { Set-LockHolder $holder '' }
