#nullable enable
using Android.App;
using Android.Content;
using Android.Widget;
using PristonTale.Contracts.Sessions;
using PristonTale.Persistence.Abstractions.Accounts;
#if ETERVALE_LOCAL_SERVER
using PristonTale.Persistence.Sqlite;
#endif
using PristonTale.Protocol.Transport;

namespace EtervaleAndroidGame;

public sealed partial class MainActivity
{
    private bool _accountOperation;
#if ETERVALE_LOCAL_SERVER
    private const int AccountDocumentRequest = 7814;
    private TaskCompletionSource<Android.Net.Uri?>? _accountDocument;
    private string LocalWorldRoot => Path.Combine(FilesDir!.AbsolutePath, "local-server");
    private string LocalWorldDatabase => Path.Combine(LocalWorldRoot, "pristontale.db");

#endif

    private void AccountMessage(string message)
    {
        if (IsFinishing || IsDestroyed)
        {
            return;
        }
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("Contas e personagens");
        builder.SetMessage(message);
        builder.SetPositiveButton("OK", (_, _) => { });
        builder.Show();
    }

    private Task<int> AccountChoice(string title, string[] choices)
    {
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(title);
        builder.SetItems(choices, (_, args) => completion.TrySetResult(args.Which));
        builder.SetNegativeButton("Cancelar", (_, _) => completion.TrySetResult(-1));
        var dialog = builder.Create() ?? throw new InvalidOperationException("Dialog unavailable.");
        dialog.DismissEvent += (_, _) => completion.TrySetResult(-1);
        dialog.Show();
        return completion.Task;
    }

    private Task<(string User, string Password)?> AccountCredentials(string title, bool newAccount)
    {
        var completion = new TaskCompletionSource<(string, string)?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var panel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.SetPadding(24, 12, 24, 12);
        var user = new EditText(this) { Hint = "Conta", InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationVisiblePassword };
        user.SetSingleLine(true);
        var password = new EditText(this) { Hint = newAccount ? "Nova password (mín. 8 caracteres)" : "Password", InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword };
        password.SetSingleLine(true);
        var confirm = new EditText(this) { Hint = "Confirmar password", InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword };
        confirm.SetSingleLine(true);
        var message = new TextView(this);
        var submit = new Button(this) { Text = newAccount ? "Criar conta" : "Continuar" };
        submit.SetAllCaps(false);
        panel.AddView(user);
        panel.AddView(password);
        if (newAccount)
        {
            panel.AddView(confirm);
        }
        panel.AddView(message);
        panel.AddView(submit);
        var scroll = new ScrollView(this);
        scroll.AddView(panel);
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(title);
        builder.SetView(scroll);
        builder.SetNegativeButton("Cancelar", (_, _) => completion.TrySetResult(null));
        var dialog = builder.Create() ?? throw new InvalidOperationException("Dialog unavailable.");
        dialog.DismissEvent += (_, _) => completion.TrySetResult(null);
        submit.Click += (_, _) =>
        {
            var name = (user.Text ?? "").Trim();
            var secret = password.Text ?? "";
            if (newAccount && (!AccountRegistration.IsValid(name, secret) || secret != confirm.Text))
            {
                message.Text = "Conta: 3–32 letras ASCII, números, _ ou -. Password: mínimo 8 caracteres; confirma a password.";
                return;
            }
            if (name.Length == 0 || secret.Length == 0)
            {
                message.Text = "Preenche os dois campos.";
                return;
            }
            completion.TrySetResult((name, secret));
            password.Text = "";
            confirm.Text = "";
            dialog.Dismiss();
        };
        dialog.Show();
        return completion.Task;
    }

    // The original login screen remains the only place where a play session is authenticated.
    // Probe the exact pinned endpoint before offering remote account creation.
    private async Task<bool> ChooseRemoteAccountAsync(string endpoint)
    {
        if (_accountOperation || Volatile.Read(ref _gameRunning) != 0)
        {
            return false;
        }
        _accountOperation = true;
        try
        {
            LauncherTrace("remote.tls.probe.start");
            await AccountRegistrationClient.ProbeAsync(endpoint);
            LauncherTrace("remote.tls.probe.ok");
            var choice = await AccountChoice("Servidor TLS validado", ["Entrar com conta existente", "Criar conta remota"]);
            if (choice == 0)
            {
                return true;
            }
            if (choice != 1)
            {
                return false;
            }
            var credentials = await AccountCredentials("Criar conta remota", true);
            if (credentials is not { } value)
            {
                return false;
            }
            LauncherTrace("remote.register.start");
            var result = await AccountRegistrationClient.RegisterAsync(endpoint, value.User, value.Password);
            LauncherTrace($"remote.register.result={result}");
            if (result != LoginFailure.None)
            {
                AccountMessage("Registo recusado. O servidor pode ter o registo desativado, estar ocupado ou a conta já existir.");
                return false;
            }
            return await AccountChoice("Conta criada. Entra com as novas credenciais no ecrã de login.", ["Jogar"]) == 0;
        }
        catch (Exception ex)
        {
            LauncherFailure("remote.account", ex);
            AccountMessage("Ligação/registo: " + ex.GetBaseException().Message);
            return false;
        }
        finally
        {
            _accountOperation = false;
        }
    }

#if ETERVALE_LOCAL_SERVER
    private async Task<bool> CreateLocalAccountAsync()
    {
        var credentials = await AccountCredentials("Criar conta local", true);
        if (credentials is not { } value)
        {
            return false;
        }
        await Task.Run(() =>
        {
            LocalAccountTransfer.RequireNoPendingSaves(Path.Combine(LocalWorldRoot, "save-journal"));
            LocalAccountTransfer.CreateAccount(LocalWorldDatabase, value.User, value.Password);
        });
        return true;
    }

    private async Task<bool> ChooseLocalAccountAsync()
    {
        if (_accountOperation || Volatile.Read(ref _gameRunning) != 0)
        {
            return false;
        }
        _accountOperation = true;
        try
        {
            LauncherTrace($"local.account.database exists={File.Exists(LocalWorldDatabase)}");
            if (!File.Exists(LocalWorldDatabase))
            {
                throw new InvalidOperationException("A base de dados do mundo local ainda não está instalada. Consulta a documentação.");
            }
            var choice = await AccountChoice("Mundo local", ["Entrar com conta existente", "Criar conta local"]);
            if (choice == 0)
            {
                return true;
            }
            if (choice != 1)
            {
                return false;
            }
            if (!await CreateLocalAccountAsync())
            {
                return false;
            }
            return await AccountChoice("Conta criada. Entra com as novas credenciais.", ["Jogar"]) == 0;
        }
        catch (Exception ex)
        {
            LauncherFailure("local.account", ex);
            AccountMessage(ex.GetBaseException().Message);
            return false;
        }
        finally
        {
            _accountOperation = false;
        }
    }

    private async Task ManageLocalAccountsAsync()
    {
        if (_accountOperation || Volatile.Read(ref _gameRunning) != 0)
        {
            return;
        }
        _accountOperation = true;
        try
        {
            var choice = await AccountChoice("Gerir contas e personagens", ["Criar conta local", "Importar conta e personagens", "Exportar conta e personagens"]);
            if (choice < 0)
            {
                return;
            }
            if (!File.Exists(LocalWorldDatabase))
            {
                throw new InvalidOperationException("A base de dados do mundo local ainda não está instalada. Consulta a documentação de instalação.");
            }
            LocalAccountTransfer.RequireNoPendingSaves(Path.Combine(LocalWorldRoot, "save-journal"));
            if (choice == 0)
            {
                if (await CreateLocalAccountAsync())
                {
                    AccountMessage("Conta criada. Escolhe Jogar offline e entra com as novas credenciais.");
                }
            }
            else if (choice == 1)
            {
                if (await AccountChoice("Importa apenas backups de uma origem que controlas. Será criada uma conta nova; nada será substituído.", ["Escolher ficheiro JSON"]) != 0)
                {
                    return;
                }
                var uri = await ChooseAccountDocumentAsync(false);
                if (uri is null)
                {
                    return;
                }
                var credentials = await AccountCredentials("Conta de destino", true);
                if (credentials is not { } value)
                {
                    return;
                }
                var count = await Task.Run(() =>
                {
                    using var input = ContentResolver?.OpenInputStream(uri) ?? throw new IOException("Cannot open backup.");
                    return LocalAccountTransfer.Import(LocalWorldDatabase, LocalAccountTransfer.ReadFile(input), value.User, value.Password);
                });
                AccountMessage($"Importação concluída: {count} personagens. Entra no mundo local com a nova conta.");
            }
            else if (choice == 2)
            {
                var credentials = await AccountCredentials("Exportar conta local", false);
                if (credentials is not { } value)
                {
                    return;
                }
                var bytes = await Task.Run(() => LocalAccountTransfer.Export(LocalWorldDatabase, value.User, value.Password));
                var uri = await ChooseAccountDocumentAsync(true);
                if (uri is null)
                {
                    return;
                }
                await Task.Run(() =>
                {
                    using var output = ContentResolver?.OpenOutputStream(uri, "w") ?? throw new IOException("Cannot write backup.");
                    output.Write(bytes);
                    output.Flush();
                });
                AccountMessage("Backup exportado. Guarda-o num local seguro.");
            }
        }
        catch (Exception ex)
        {
            LauncherFailure("local.manage", ex);
            AccountMessage(ex.GetBaseException().Message);
        }
        finally
        {
            _accountOperation = false;
        }
    }

    // Activity result is used deliberately: no broad storage permissions and no file-path assumptions.
#pragma warning disable CS0618, CS0672
    private async Task<Android.Net.Uri?> ChooseAccountDocumentAsync(bool export)
    {
        if (_accountDocument is not null)
        {
            throw new InvalidOperationException("A document request is already open.");
        }
        var result = new TaskCompletionSource<Android.Net.Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _accountDocument = result;
        try
        {
            var intent = new Intent(export ? Intent.ActionCreateDocument : Intent.ActionOpenDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType(export ? "application/json" : "*/*");
            if (export)
            {
                intent.PutExtra(Intent.ExtraTitle, "etervale-account.json");
            }
            StartActivityForResult(intent, AccountDocumentRequest);
            return await result.Task;
        }
        finally
        {
            _accountDocument = null;
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == AccountDocumentRequest)
            _accountDocument?.TrySetResult(resultCode == Result.Ok ? data?.Data : null);
    }
#pragma warning restore CS0618, CS0672
#endif
}
