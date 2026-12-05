"""Small desktop preset editor; no game UI automation."""
import tkinter as tk
from tkinter import ttk, messagebox
from spawner import ROOT, load, save, build

def main(check=False):
    catalog = load(ROOT / 'artifacts/catalog.json')
    config = load(ROOT / 'config.json')
    window = tk.Tk()
    if config.get('onDemand'):
        window.title('MonsterSpawner')
        if check:
            window.withdraw()
            window.destroy()
            print('Verified on-demand setup opens without requiring a species/count preset.')
            return
        panel = ttk.Frame(window,padding=20)
        panel.pack(fill='both',expand=True)
        ttk.Label(panel,text='Choose monsters in the game.',font=('Segoe UI',16,'bold')).pack(anchor='w')
        ttk.Label(panel,text='F7 / F8: select monster\nF6: spawn one',padding=(0,12)).pack(anchor='w')
        def rebuild():
            import subprocess
            result=subprocess.run(['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',str(ROOT/'scripts/Build.ps1')])
            if result.returncode:
                messagebox.showerror('MonsterSpawner','Build failed; see console output.')
            else:
                messagebox.showinfo('MonsterSpawner','Catalog and plugin built. Apply your profile before launching.')
        ttk.Button(panel,text='Rebuild catalog and plugin',command=rebuild).pack(anchor='w')
        window.mainloop()
        return
    if check:
        window.withdraw()
    window.title('MonsterSpawner')
    window.geometry('670x510')
    window.minsize(600, 450)
    frame = ttk.Frame(window, padding=16)
    frame.pack(fill='both', expand=True)
    ttk.Label(frame, text='MonsterSpawner', font=('Segoe UI', 18, 'bold')).pack(anchor='w')
    ttk.Label(frame, text='Add monsters at their native locations. Counts are extra copies.').pack(anchor='w', pady=(0,12))
    maps = {entry['name']: key for key, entry in catalog['maps'].items()}
    map_name = tk.StringVar(value=catalog['maps'][config['map']]['name'])
    map_box = ttk.Combobox(frame, values=list(maps), textvariable=map_name, state='readonly')
    map_box.pack(fill='x')
    lists = ttk.Frame(frame)
    lists.pack(fill='both', expand=True, pady=12)
    left = ttk.Frame(lists); left.pack(side='left', fill='both', expand=True)
    right = ttk.Frame(lists); right.pack(side='right', fill='both', expand=True, padx=(12,0))
    ttk.Label(left, text='Available monsters').pack(anchor='w')
    available = tk.Listbox(left, exportselection=False)
    available.pack(fill='both', expand=True)
    ttk.Label(right, text='Your preset').pack(anchor='w')
    selected = tk.Listbox(right, exportselection=False)
    selected.pack(fill='both', expand=True)
    choices = list(config['monsters'])
    monsters = []
    def refresh_selected():
        selected.delete(0, 'end')
        for entry in choices:
            name = next((x['name'] for x in monsters if x['id'] == entry['monster']), entry['monster'])
            selected.insert('end', f"{entry['count']} x {name}")
    def refresh_map(event=None):
        nonlocal monsters, choices
        stage = maps[map_name.get()]
        monsters = sorted((x for x in catalog['monsters'] if x['map'] == stage), key=lambda x:x['name'])
        available.delete(0, 'end')
        for monster in monsters:
            available.insert('end', monster['name'])
        choices = [x for x in choices if any(y['id'] == x['monster'] for y in monsters)]
        refresh_selected()
    map_box.bind('<<ComboboxSelected>>', refresh_map)
    controls = ttk.Frame(frame); controls.pack(fill='x')
    ttk.Label(controls, text='Extra count:').pack(side='left')
    count = ttk.Spinbox(controls, from_=1, to=9982, width=7)
    count.set('1'); count.pack(side='left', padx=6)
    def select_preset(event=None):
        if selected.curselection():
            entry = choices[selected.curselection()[0]]
            count.set(str(entry['count']))
            available.selection_clear(0, 'end')
            for index, monster in enumerate(monsters):
                if monster['id'] == entry['monster']:
                    available.selection_set(index); available.see(index)
                    break
    selected.bind('<<ListboxSelect>>', select_preset)
    def add():
        if not available.curselection():
            return
        try:
            amount = int(count.get())
            if amount < 1:
                raise ValueError()
            monster = monsters[available.curselection()[0]]
            choices[:] = [x for x in choices if x['monster'] != monster['id']]
            choices.append({'monster': monster['id'], 'count': amount})
            refresh_selected()
        except ValueError:
            messagebox.showerror('MonsterSpawner', 'Enter a positive whole number.')
    def remove():
        if selected.curselection():
            choices.pop(selected.curselection()[0]); refresh_selected()
    ttk.Button(controls, text='Add / update', command=add).pack(side='left')
    ttk.Button(controls, text='Remove selected', command=remove).pack(side='right')
    status = tk.StringVar(value='Choose a map and extra counts, then build your preset.')
    ttk.Label(frame, textvariable=status, wraplength=620).pack(anchor='w', pady=12)
    ttk.Label(frame, text='Native-map candidates; additional species and high counts are experimental.', wraplength=620).pack(anchor='w')
    dynamic = tk.BooleanVar(value=bool(config.get('dynamicProof', False)))
    ttk.Checkbutton(frame, text='Dynamic proof: defer Rathalos until F6 in-game', variable=dynamic).pack(anchor='w')
    buttons = ttk.Frame(frame); buttons.pack(fill='x', pady=(12,0))
    def apply():
        try:
            if not choices:
                raise ValueError('Add at least one monster to the preset.')
            preset = {'schema':1, 'map':maps[map_name.get()], 'monsters':choices, 'dynamicProof':dynamic.get()}
            result = build(preset)
            save(ROOT / 'config.json', preset)
            status.set(f"Built: {result['extraMonsters']} extra monster(s) in {result['mapName']}. Enable it with your personal profiles tool.")
        except Exception as error:
            messagebox.showerror('MonsterSpawner', str(error))
    ttk.Button(buttons, text='Save and build preset', command=apply).pack(side='left')
    refresh_map()
    if check:
        window.update_idletasks()
        assert available.size() > 0 and selected.size() == len(config['monsters'])
        assert window.minsize() == (600, 450)
        window.destroy()
        print('Verified preset editor creates map/species/count controls without opening a visible window.')
        return
    window.mainloop()

if __name__ == '__main__':
    import sys
    main('--check' in sys.argv)
