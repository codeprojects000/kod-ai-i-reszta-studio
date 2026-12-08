# Kod, AI i reszta — STUDIO

STUDIO to aplikacja dla Windows do **testowania i obsługi lokalnych modeli AI**. Łączy się z Ollamą na tym samym komputerze. Po pobraniu modelu rozmowy i eksperymenty można prowadzić bez internetu.

W STUDIO możesz porównywać odpowiedzi modeli, zorganizować pojedynek dwóch modeli w jednej rozmowie i sprawdzić, ile trwała odpowiedź oraz jak zmieniało się obciążenie komputera. Aplikacja umożliwia też analizę obrazów z kompatybilnym modelem, korzystanie z prostych lokalnych narzędzi oraz zapis i uruchamianie wygenerowanych stron i gier HTML w podglądzie.

## Pierwsze uruchomienie

1. Zainstaluj i uruchom [Ollamę dla Windows](https://ollama.com/download/windows).
2. W PowerShellu pobierz przynajmniej jeden model. Na początek możesz użyć Qwena w wersji 4B:

   ```powershell
   ollama pull qwen3.5:4b
   ollama list
   ```

   Alternatywa do samego tekstu to `ollama pull qwen2.5:7b`. Karta modelu z rozmiarem i obsługiwanymi funkcjami jest w [bibliotece Ollamy](https://ollama.com/library/qwen3.5:4b).

3. Uruchom `STUDIO.exe` i wybierz pobrany model z listy u góry. Jeśli lista jest pusta, upewnij się, że Ollama działa, i kliknij **Odśwież**.

Ollama i parametry modeli są instalowane osobno. STUDIO odwołuje się do lokalnego adresu `http://127.0.0.1:11434`. Podgląd HTML korzysta z [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).

## Kompilacja ze źródeł

Na Windows x64 z zainstalowanym [.NET SDK](https://dotnet.microsoft.com/download) wykonaj w głównym folderze repozytorium:

```powershell
dotnet build .\src\Studio\Studio.csproj -c Release
& ".\src\Studio\bin\Release\net48\STUDIO.exe"
```

Pierwsza kompilacja pobierze zależności NuGet. Jeżeli kopiujesz wersję skompilowaną na inny komputer, skopiuj cały folder wynikowy razem z bibliotekami WebView2.

## Projekt

Projekt powstał w ramach kanału **Kod, AI i reszta** jako stanowisko do testów AI offline. Kod to C# i Windows Forms. [Kanał na YouTube](https://www.youtube.com/@kodaiireszta)
