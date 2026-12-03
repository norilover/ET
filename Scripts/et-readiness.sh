#!/bin/sh
# 只读 exec readinessProbe：任何缺失、超期、排空或启动实例变化都返回失败。
set -efu
: "${ET_POD_UID:?}" "${ET_MAINTENANCE_DIR:?}"
case "$ET_MAINTENANCE_DIR" in /*) ;; *) exit 1 ;; esac
cd "$ET_MAINTENANCE_DIR"
[ ! -e drain ]
IFS=' ' read -r pod boot pid start expires extra < ready
[ -n "$boot" ] && [ "$pod" = "$ET_POD_UID" ] && [ -z "$extra" ] || exit 1
case "$pid:$start:$expires" in *[!0-9:]*|:*|*::*|*:) exit 1 ;; esac
IFS= read -r inventory < inventory.xml
case "$inventory" in *"process=\"$boot\""*) ;; *) exit 1 ;; esac
case "$inventory" in *'complete="true"'*) ;; *) exit 1 ;; esac
IFS= read -r stat < "/proc/$pid/stat"
# 删除可包含空格、括号的进程名，余下从字段 3 起；第 22 字段为 starttime。
set -- ${stat##*) }
[ "$#" -ge 20 ] || exit 1
case "$1" in Z|X|x) exit 1 ;; esac
shift 19
[ "$1" = "$start" ]
IFS=' ' read -r uptime rest < /proc/uptime
[ "${uptime%%.*}" -lt "$expires" ]
# 完成核验前若 Pod 开始排空或有场景撤销就绪，立即返回失败。
IFS=' ' read -r finalPod finalBoot finalPid finalStart finalExpiry extra < ready
[ "$finalPod $finalBoot $finalPid $finalStart" = "$pod $boot $pid $start" ]
IFS=' ' read -r uptime rest < /proc/uptime
[ "${uptime%%.*}" -lt "$finalExpiry" ] && [ ! -e drain ]
