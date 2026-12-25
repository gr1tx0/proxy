Как запускать
В cmd заходите в директорию C:\Users\user\.config\opencode\ptnad-proxy и прописываете команду, см ниже
```text
ptnad-proxy.exe 18080 192.168.215.60 443
                  │         │          │
                  │         │          └─ Порт сервера PT NAD (443 = HTTPS)
                  │         └─ IP сервера PT NAD
                  └─ Локальный порт для прослушивания
```
## Компиляция Proxy.cs (если нужно)

### Требование: .NET SDK 6.0+

```powershell
cd C:\Users\user\.config\opencode\ptnad-proxy
dotnet new console -n ptnad-proxy -o . --force
dotnet publish -c Release -o 
```
Способ 2: Через Visual Studio
Откройте Visual Studio
Создать новый проект → Console App (.NET Core)
Имя: ptnad-proxy
Замените Program.cs на код из Proxy.cs
Сборка → Опубликовать → Release
Найдите ptnad-proxy.exe в bin\Release\net6.0\publish\
