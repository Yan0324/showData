echo "=== 当前进程 ==="
pgrep -af 'AutoFeeding|WeighSense|showData' || echo "(两个业务程序都没在跑)"
echo
echo "=== 5577 监听 ==="
ss -tlnp 2>/dev/null | grep 5577
echo
echo "=== 部署目录现状 ==="
ls -la /home/qt/win/weighing-verification/WeighSense/showData* 2>/dev/null
echo
echo "=== 已部署的 appsettings trigger 段 ==="
python3 -c "import json,re;d=open('/home/qt/win/weighing-verification/WeighSense/appsettings.json').read();d=re.sub(r'//.*','',d);print(json.dumps(json.loads(d)['trigger'],ensure_ascii=False,indent=2))" 2>&1