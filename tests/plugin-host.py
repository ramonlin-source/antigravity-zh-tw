import subprocess,json,os,pathlib,time,shutil,tempfile
root=pathlib.Path(__file__).resolve().parents[1]
exe=[os.environ.get('DOTNET_EXE','dotnet'),str(root/'src/PluginHost/bin/Debug/net10.0/AntigravityZhPlugin.dll')]
html=root/'plugin-ui/control.html';shutil.copy2(html,root/'src/PluginHost/bin/Debug/net10.0/control.html')
env=dict(os.environ)
p=subprocess.Popen(exe,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True,env=env)
def rpc(i,method,params={}):
 p.stdin.write(json.dumps(dict(jsonrpc='2.0',id=i,method=method,params=params))+'\n');p.stdin.flush();s=p.stdout.readline();assert s,s or p.stderr.read();r=json.loads(s);assert r['id']==i;return r
assert rpc(1,'initialize')['result']['capabilities']['tools']=={}
tools=rpc(2,'tools/list')['result']['tools'];assert len(tools)==3
assert next(x for x in tools if x['name']=='zh_action')['_meta']['ui']['visibility']==['app']
assert len(rpc(3,'resources/read',dict(uri='ui://agzh/control.html'))['result']['contents'][0]['text'])>10000
assert 'error' in rpc(4,'resources/read',dict(uri='file:///etc/passwd'))
assert 'error' in rpc(5,'tools/call',dict(name='zh_action',arguments=dict(action='execute')))
assert 'error' in rpc(6,'tools/call',dict(name='zh_action',arguments=dict(action='import',dictionary='{}')))
assert 'structuredContent' in rpc(7,'tools/call',dict(name='zh_status'))['result']
p.stdin.close();assert p.wait(timeout=10)==0
print('PASS MCP stdio initialization, tool metadata, UI resource, invalid resource/action/dictionary rejection, plain text status',flush=True)
# Exercise the actual persistent worker using a synthetic official archive and fuse fixture.
with tempfile.TemporaryDirectory(dir=root/'tests/artifacts',prefix='agzh-worker-test-') as tmp:
 tmp=pathlib.Path(tmp);data=tmp/'AntigravityZhUpdater';data.mkdir();app=tmp/'installation';(app/'resources').mkdir(parents=True)
 archive=app/'resources/app.asar';original=(root/'tests/artifacts/original.asar').read_bytes();archive.write_bytes(original)
 shutil.copy2(root/'tests/artifacts/fixture.exe',app/'Antigravity.exe')
 (data/'settings.json').write_text(json.dumps(dict(ArchivePath=str(archive),Automatic=False)))
 (data/'requests').mkdir()
 env['XDG_DATA_HOME']=str(tmp)
 worker=subprocess.Popen(exe+['--worker'],env=env,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
 def status():
  try:return json.loads((data/'plugin-status.json').read_text())
  except:return {}
 def wait(pred,seconds=40):
  end=time.time()+seconds
  while time.time()<end:
   if pred():return
   if worker.poll() is not None:raise Exception(worker.stderr.read())
   time.sleep(.2)
  raise Exception('worker timeout: '+str(status()))
 def command(n,action,**kwargs):(data/'requests'/f'{n:03}.json').write_text(json.dumps(dict(action=action,**kwargs)))
 try:
  wait(lambda:status().get('state')=='compatible')
  command(1,'apply');wait(lambda:status().get('state') in ['applied','managed'])
  assert archive.read_bytes()!=original;assert len(list((data/'backups').glob('*.asar')))==1
  command(2,'import',dictionary='{"Custom test":"自訂測試"}');wait(lambda:'Custom test' in json.loads((data/'dictionary.json').read_text()))
  command(3,'restore');wait(lambda:archive.read_bytes()==original)
  assert not json.loads((data/'settings.json').read_text())['Automatic']
  assert not (data/'plugin-restore.pending').exists()
  print('PASS persistent worker queued apply, backup, JSON merge, queued exact restore, automatic disabled',flush=True)
 finally:
  worker.terminate();worker.wait(timeout=10)
