using System.ComponentModel.DataAnnotations;
using DocuFlowAI.Data;
using DocuFlowAI.Models;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Admin;

public class UsersModel(UserManager<ApplicationUser> userManager, AuditTrailWriter audit, AppDbContext context) : PageModel
{
    [BindProperty] public UserInput Input { get; set; } = new();
    public List<UserRow> Users { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken) => await LoadUsersAsync(cancellationToken);

    public async Task<IActionResult> OnPostCreateAsync(CancellationToken cancellationToken)
    {
        Input.Email = (Input.Email ?? "").Trim();
        Input.DisplayName = (Input.DisplayName ?? "").Trim();
        if (Input.Role is not ("Admin" or "User"))
            ModelState.AddModelError("Input.Role", "Choisis un rôle valide.");

        if (ModelState.IsValid)
        {
            var existing = await userManager.FindByEmailAsync(Input.Email);
            if (existing is not null)
                ModelState.AddModelError("Input.Email", "Un compte existe déjà avec cette adresse.");
        }

        if (ModelState.IsValid)
        {
            var user = new ApplicationUser
            {
                UserName = Input.Email,
                Email = Input.Email,
                DisplayName = string.IsNullOrWhiteSpace(Input.DisplayName) ? Input.Email : Input.DisplayName,
                EmailConfirmed = true
            };
            var createResult = await userManager.CreateAsync(user, Input.Password);
            if (createResult.Succeeded)
            {
                var roleResult = await userManager.AddToRoleAsync(user, Input.Role);
                if (!roleResult.Succeeded)
                {
                    await userManager.DeleteAsync(user);
                    foreach (var error in roleResult.Errors) ModelState.AddModelError(string.Empty, error.Description);
                }
                else
                {
                    audit.Add("Création de compte", "Utilisateur", user.Id, $"Compte {user.Email} créé avec le rôle {Input.Role}.");
                    await context.SaveChangesAsync(cancellationToken);
                    TempData["UserMessage"] = $"Le compte {user.Email} a été créé.";
                    return RedirectToPage();
                }
            }
            else
            {
                foreach (var error in createResult.Errors) ModelState.AddModelError(string.Empty, error.Description);
            }
        }

        await LoadUsersAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostUpdateAsync(string userId, string displayName, string role, CancellationToken cancellationToken)
    {
        displayName = (displayName ?? "").Trim();
        role = (role ?? "").Trim();
        if (role is not ("Admin" or "User"))
        {
            TempData["UserMessage"] = "Le rôle demandé est invalide.";
            return RedirectToPage();
        }

        var user = await userManager.FindByIdAsync(userId);
        if (user is null) return NotFound();
        var currentRoles = await userManager.GetRolesAsync(user);
        var currentRole = currentRoles.Contains("Admin") ? "Admin" : "User";
        if (currentRole == "Admin" && role == "User")
        {
            if (string.Equals(user.Id, userManager.GetUserId(User), StringComparison.Ordinal))
            {
                TempData["UserMessage"] = "Tu ne peux pas retirer ton propre rôle Administrateur.";
                return RedirectToPage();
            }
            var admins = await userManager.GetUsersInRoleAsync("Admin");
            if (admins.Count <= 1)
            {
                TempData["UserMessage"] = "Le dernier compte Administrateur ne peut pas être rétrogradé.";
                return RedirectToPage();
            }
        }

        var oldDisplayName = user.DisplayName;
        user.DisplayName = string.IsNullOrWhiteSpace(displayName) ? user.Email ?? user.UserName : displayName;
        var updateResult = await userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            TempData["UserMessage"] = string.Join(" ", updateResult.Errors.Select(error => error.Description));
            return RedirectToPage();
        }

        if (currentRole != role)
        {
            if (currentRoles.Count > 0)
            {
                var removeResult = await userManager.RemoveFromRolesAsync(user, currentRoles);
                if (!removeResult.Succeeded)
                {
                    user.DisplayName = oldDisplayName;
                    await userManager.UpdateAsync(user);
                    TempData["UserMessage"] = string.Join(" ", removeResult.Errors.Select(error => error.Description));
                    return RedirectToPage();
                }
            }
            var addResult = await userManager.AddToRoleAsync(user, role);
            if (!addResult.Succeeded)
            {
                await userManager.AddToRoleAsync(user, currentRole);
                user.DisplayName = oldDisplayName;
                await userManager.UpdateAsync(user);
                TempData["UserMessage"] = string.Join(" ", addResult.Errors.Select(error => error.Description));
                return RedirectToPage();
            }
        }

        audit.Add("Modification de compte", "Utilisateur", user.Id,
            $"Compte {user.Email} modifié (nom affiché ou rôle {role}).");
        await context.SaveChangesAsync(cancellationToken);
        TempData["UserMessage"] = $"Le compte {user.Email} a été modifié.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(string userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null) return NotFound();
        if (string.Equals(user.Id, userManager.GetUserId(User), StringComparison.Ordinal))
        {
            TempData["UserMessage"] = "Tu ne peux pas supprimer ton propre compte pendant ta session.";
            return RedirectToPage();
        }

        var roles = await userManager.GetRolesAsync(user);
        if (roles.Contains("Admin"))
        {
            var admins = await userManager.GetUsersInRoleAsync("Admin");
            if (admins.Count <= 1)
            {
                TempData["UserMessage"] = "Le dernier compte Administrateur ne peut pas être supprimé.";
                return RedirectToPage();
            }
        }

        var email = user.Email ?? user.UserName ?? user.Id;
        var deleteResult = await userManager.DeleteAsync(user);
        if (!deleteResult.Succeeded)
        {
            TempData["UserMessage"] = string.Join(" ", deleteResult.Errors.Select(error => error.Description));
            return RedirectToPage();
        }
        audit.Add("Suppression de compte", "Utilisateur", user.Id,
            $"Compte {email} supprimé; les événements historiques restent conservés.");
        await context.SaveChangesAsync(cancellationToken);
        TempData["UserMessage"] = $"Le compte {email} a été supprimé.";
        return RedirectToPage();
    }

    private async Task LoadUsersAsync(CancellationToken cancellationToken)
    {
        var users = await userManager.Users.AsNoTracking().OrderBy(user => user.Email).Take(200).ToListAsync(cancellationToken);
        Users = [];
        foreach (var user in users)
        {
            var roles = await userManager.GetRolesAsync(user);
            Users.Add(new UserRow(user.Id, user.Email ?? user.UserName ?? "", user.DisplayName ?? "", roles.Contains("Admin") ? "Admin" : "User"));
        }
    }

    public sealed class UserInput
    {
        [Required(ErrorMessage = "L’adresse courriel est obligatoire."), EmailAddress, StringLength(256)]
        public string Email { get; set; } = "";
        [StringLength(120)] public string DisplayName { get; set; } = "";
        [Required, MinLength(8), StringLength(100)] public string Password { get; set; } = "";
        [Required] public string Role { get; set; } = "User";
    }

    public sealed record UserRow(string Id, string Email, string DisplayName, string Role);
}
