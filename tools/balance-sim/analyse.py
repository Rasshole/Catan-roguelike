import pandas as pd, json, re, math
d=pd.read_csv('/workspace/catan-sim/results-v158.csv')
g=d.drop_duplicates('game')
old=pd.read_csv('/workspace/catan-sim/results-v157.csv')
print(pd.crosstab(g.seats,g.fishermen))
print(pd.crosstab(g.seats,g['map']))
print('seeds',g.seed.min(),g.seed.max(),len(g),g.end_reason.value_counts().to_dict())
src=open('/cursor/stores/user/grok-bot/agents/097041b2-1b73-4117-8766-2e37734f1dba/assets/01MB4AWN6JVWGRDWZV2TVGN5SF.txt').read()
src=src[src.index('import { Page'):src.rindex('}')+1]
J=lambda v: json.dumps(v,ensure_ascii=False,separators=(',',':'))
def name(v):
 if v=='TwinHarbours':return 'Harbour Road'
 if v=='Diverse':return 'Five Harvests'
 return re.sub(r'(?<=[a-z])(?=[A-Z])',' ',v)
def dk(x,n=1):return f'{x:.{n}f}'.replace('.',',')
def rnd(x):return int(math.floor(x+.5))
def groups(x):
 return [x[x.civ=='SunKingdom'],x[(x.civ=='SunKingdom')&(x.trait!='ToughHide')],x[(x.civ=='SunKingdom')&(x.trait=='ToughHide')]]

blocks=[]
for p in [4,5]:
 x=d[(d.seats==p)&(d.end_reason=='win')]
 gg=g[g.seats==p]
 print('\n====',p,'====')
 fields={}
 for cat,col in [('leaders','civ'),('traits','trait'),('quests','quest')]:
  arr=[]
  for k,s in x.groupby(col):
   arr.append([name(k),len(s),int(s.seat_winner.sum())])
  arr.sort(key=lambda r:-r[2]/r[1])
  fields[cat]=arr
 masks=[('Combo: Sun Kingdom + Tough Hide',(x.civ=='SunKingdom')&(x.trait=='ToughHide')),
 ('Sun Kingdom uden Tough Hide',(x.civ=='SunKingdom')&(x.trait!='ToughHide')),
 ('Tough Hide uden Sun Kingdom',(x.civ!='SunKingdom')&(x.trait=='ToughHide'))]
 combos=[[n,len(x[m]),int(x[m].seat_winner.sum())] for n,m in masks]
 fields['traits']+=combos
 fields['quests_done']={name(k):round(100*s.quest_done.mean(),1) for k,s in x.groupby('quest')}
 fields['seats']=[[f'Plads {i+1}',len(x[x.seat==i]),int(x[x.seat==i].seat_winner.sum())] for i in range(p)]
 fields['boot']=[]
 for n,m in [('Har støvlen',x.boot_holder==1),('Uden støvlen',(x.boot_holder==0)&(x.boot_seat>=0))]:
  fields['boot'].append([n,int(m.sum()),int(x[m].seat_winner.sum())])
 fish=[]
 for n,v in [('2 fisk',gg.spend2),('3 fisk',gg.spend3),('4 fisk',gg.spend4+gg.fish_for_card),('5 fisk',gg.spend5),('7 fisk',gg.spend7),('Giv støvlen videre',gg.pass_boot)]:
  fish.append([n,int(v.sum()),int((v>0).sum())])
 fields['fish']=fish
 bins=[(1,5),(6,10),(11,15),(16,20),(21,25),(26,30),(31,10000)] if p==4 else [(1,5),(6,10),(11,15),(16,20),(21,10000)]
 lens=[]
 for lo,hi in bins:
  s=gg[(gg.rounds>=lo)&(gg.rounds<=hi)]
  lens.append([f'{lo}–{hi} runder' if hi<10000 else f'{lo}+ runder',len(s),round(100*(s.boot_seat>=0).mean(),1) if len(s) else 0])
 fields['length']=lens
 print('rounds',gg.rounds.mean(),'median',gg.rounds.median(),'turns',gg.turns.mean(),gg.end_reason.value_counts().to_dict())
 for cat in ['leaders','traits','quests','seats','boot']:
  print('--',cat)
  for n,c,w in (fields[cat][:8] if cat=='traits' else fields[cat]):
   print(n,c,w,f'{100*w/c:.1f}%',rnd(100*w/c*p), ('done %.1f%%'%fields['quests_done'][n]) if cat=='quests' else '')
 for n,c,w in combos: print('combo',n,c,w,f'{100*w/c:.1f}%',rnd(100*w/c*p))
 print('fish',fish,'length',lens)
 lines=[]
 for cat in ['leaders','traits','quests','done','seats','boot','fish','length']:
  key='quests_done' if cat=='done' else cat
  lines.append(f'    {cat}: {J(fields[key])},')
 lines.append(f'    rounds:{dk(gg.rounds.mean()).replace(",",".")}, median:{int(gg.rounds.median())}, turns:{round(gg.turns.mean(),1)},')
 blocks.append(f'  {p}: {{\n'+'\n'.join(lines)+'\n  }')

a=src.index('= {\n  4: {')+len('= {\n')
b=src.index('\n};\n\nconst fishDesc')
src=src[:a]+',\n'.join(blocks)+src[b:]
open('generated158.txt','w').write(src)
for ver,df in [(157,old),(158,d)]:
 for p in [4,5]:
  x=df[(df.seats==p)&(df.end_reason=='win')]
  print(ver,p,[(n,len(s),dk(100*s.seat_winner.mean()),rnd(100*s.seat_winner.mean()*p)) for n,s in zip(['all','alone','combo'],groups(x))])
