using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Database;
using System.ComponentModel.DataAnnotations;

namespace SharpPress.Pages
{
    public class RegisterModel : PageModel
    {
        [BindProperty]
        public InputModel Input { get; set; }

        private readonly Logger logger;
        private readonly FeatherDatabase database;
        private readonly ServerConfig _serverConfig;
        private readonly IAuthenticationService authService;

        public string SuccessMessage { get; set; }
        public string ErrorMessage { get; set; }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public RegisterModel(FeatherDatabase _database, IAuthenticationService authentication, Logger _logger, ServerConfig serverConfig)
        {
            logger = _logger;
            database = _database;
            authService = authentication;
            _serverConfig = serverConfig;
        }

        public async Task<IActionResult> OnGet()
        {
            var isLogedIn = await database.GetByColumn<User>("Username", User.Identity.Name);
            if (isLogedIn != null)
            {
                return Redirect("/");
            }

            return Page();
        }

        public async Task<IActionResult> OnPostAsync(string return_url = "")
        {
            if (!ModelState.IsValid)
            {
                foreach (var modelStateKey in ModelState.Keys)
                {
                    var modelStateVal = ModelState[modelStateKey];
                    foreach (var error in modelStateVal.Errors)
                    {
                        logger.LogError($"ModelState Error - Key: {modelStateKey}, Error: {error.ErrorMessage}");
                    }
                }
                return Page();
            }

            try
            {
                var user = await database.GetByColumn<User>("Email", Input.Email);
                if (user != null)
                {
                    ErrorMessage = T["core.auth.emailTaken"];
                    return Page();
                }

                var userNamed = await database.GetByColumn<User>("Username", Input.Username);
                if (userNamed != null)
                {
                    ErrorMessage = T["core.auth.usernameTaken"];
                    return Page();
                }

                if (Input.Username.Contains(" "))
                {
                    ErrorMessage = T["core.auth.usernameSpaces"];
                    return Page();
                }

                if (Input.Password != Input.ConfirmPassword)
                {
                    ErrorMessage = T["core.auth.passwordsDiffer"];
                    return Page();
                }

                var newUser = new User
                {
                    Username = Input.Username,
                    Email = Input.Email,
                    Password = authService.HashPassword(Input.Password),
                    UUID = Guid.NewGuid().ToString("N")
                };
                await database.SaveData(newUser);

                logger.Log($"🤳 New User Registered! Email: {newUser.Email}");

                string token = authService.GenerateJwtToken(newUser);
                var cookieOptions = new CookieOptions
                {
                    HttpOnly = true,
                    Expires = DateTime.UtcNow.AddHours(_serverConfig.JwtExpiryHours),
                    Secure = true,
                    SameSite = SameSiteMode.Strict,
                    IsEssential = true
                };
                Response.Cookies.Append("X-Access-Token", token, cookieOptions);

                return !string.IsNullOrWhiteSpace(return_url) && Url.IsLocalUrl(return_url) ? LocalRedirect(return_url) : Redirect("/");
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(string.Empty, T["core.auth.accountExists"]);
                logger.LogError($"OnPostRegister Error: {ex.Message}");
                return Page();
            }
        }

        public class InputModel
        {
            [Required(ErrorMessage = "core.validation.required")]
            [Display(Name = "core.auth.username")]
            public string Username { get; set; }

            [Required(ErrorMessage = "core.validation.required")]
            [EmailAddress(ErrorMessage = "core.validation.email")]
            [Display(Name = "core.auth.email")]
            public string Email { get; set; }

            [Required(ErrorMessage = "core.validation.required")]
            [DataType(DataType.Password)]
            [Display(Name = "core.auth.password")]
            public string Password { get; set; }

            [Required(ErrorMessage = "core.validation.required")]
            [DataType(DataType.Password)]
            [Compare("Password", ErrorMessage = "core.auth.passwordsDiffer")]
            [Display(Name = "core.auth.repeatPassword")]
            public string ConfirmPassword { get; set; }

            [Range(typeof(bool), "true", "true", ErrorMessage = "core.auth.acceptTermsRequired")]
            public bool AcceptTerms { get; set; }
        }
    }
}