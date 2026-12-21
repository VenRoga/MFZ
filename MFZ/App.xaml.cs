using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using MFZ.Services;
using MFZ.ViewModels;
using MFZLibCore.Interfaces;
using MFZLibCore.Services;
using Microsoft.Extensions.DependencyInjection;

namespace MFZ
{
    /// <summary>
    /// Точка входа: один экземпляр программы, контейнер зависимостей, перехват необработанных ошибок.
    /// </summary>
    public partial class App : Application
    {
        private const string Caption = "MFZ — Формирование видеоряда";
        private const string SingleInstanceName = @"Local\MFZ.VideoSequence.SingleInstance";

        private Mutex? _singleInstance;
        private ServiceProvider? _services;
        private ILogService? _log;

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Вторая копия программы могла бы перезаписать каталог, сохранённый первой
            _singleInstance = new Mutex(initiallyOwned: true, SingleInstanceName, out var createdNew);
            if (!createdNew)
            {
                _singleInstance.Dispose();
                _singleInstance = null;
                MessageBox.Show("Программа уже запущена. Переключитесь на открытое окно.",
                    Caption, MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            // Язык элементов (DatePicker, форматы дат) — как в Windows пользователя
            FrameworkElement.LanguageProperty.OverrideMetadata(
                typeof(FrameworkElement),
                new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)));

            _services = ConfigureServices();
            _log = _services.GetRequiredService<ILogService>();

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            var version = Assembly.GetExecutingAssembly().GetName().Version;
            _log.Info($"Запуск программы, версия {version}, ОС {Environment.OSVersion}");

            var window = _services.GetRequiredService<MainWindow>();
            MainWindow = window;
            window.Show();

            await window.ViewModel.InitializeAsync();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _log?.Info("Завершение работы");
            _services?.Dispose();

            if (_singleInstance is not null)
            {
                _singleInstance.ReleaseMutex();
                _singleInstance.Dispose();
            }

            base.OnExit(e);
        }

        private static ServiceProvider ConfigureServices()
        {
            var services = new ServiceCollection();

            // Данные и бизнес-логика (MFZLibCore)
            services.AddSingleton<IMetaDataStorage>(_ => new JsonMetaDataStorage());
            services.AddSingleton<IVideoCatalogService, VideoCatalogService>();
            services.AddSingleton<IPlaylistBuilderService>(_ => new PlaylistBuilderService());
            services.AddSingleton<PlaylistSessionService>();

            // Сервисы интерфейса
            services.AddSingleton<ILogService, FileLogService>();
            services.AddSingleton<IDialogService, DialogService>();
            services.AddSingleton<IShellService, ShellService>();
            services.AddSingleton<IWindowService, WindowService>();

            // Окна и вьюмодели
            services.AddSingleton<MainViewModel>();
            services.AddSingleton<MainWindow>();
            services.AddTransient<SettingsViewModel>();
            services.AddTransient<ArchiveViewModel>();

            return services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true
            });
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            _log?.Error("Необработанная ошибка в интерфейсе", e.Exception);
            MessageBox.Show(
                "Произошла непредвиденная ошибка. Работу можно продолжить, но лучше сохранить ряд и перезапустить программу.\n\n" +
                $"{e.Exception.Message}\n\nПодробности записаны в журнал:\n{_log?.LogDirectory}",
                Caption, MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }

        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            _log?.Error("Критическая ошибка, программа будет закрыта", e.ExceptionObject as Exception);
        }

        private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            _log?.Error("Необработанная ошибка фоновой операции", e.Exception);
            e.SetObserved();
        }
    }
}
