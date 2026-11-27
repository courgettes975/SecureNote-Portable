using System.Text;
using SecureNote.Core.Model;
using SecureNote.Core.Text;

namespace SecureNote.Vault.Transfer;

/// <summary>
/// Non-sensitive demonstration content: a small tree of folders, notebooks and notes that shows what the
/// application does (encodings, line endings, search, attachments, recycle bin). Entirely fictitious.
/// </summary>
public static class DemoData
{
    public const string FolderName = "Démonstration";

    /// <summary>Adds the demonstration content to an unlocked vault. Returns the number of notes created.</summary>
    public static int Populate(VaultSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var c = session.Catalog;
        var folder = c.AddFolder(FolderName);
        var start = c.AddNotebook(folder.Id, "Prise en main");
        var text = c.AddNotebook(folder.Id, "Texte et encodages");
        var legacy = c.AddNotebook(folder.Id, "Fichiers anciens", text.Id);
        var recipes = c.AddNotebook(c.AddFolder("Exemples").Id, "Recettes");
        int n = 0;

        NoteMeta Add(NotebookNode nb, string title, string body, Action<NoteMeta>? configure = null)
        {
            var note = c.AddNote(nb.Id, title);
            configure?.Invoke(note);
            session.SetNoteText(note.Id, LineEndings.Convert(body, note.LineEnding));
            n++;
            return note;
        }

        var welcome = Add(start, "Bienvenue", """
            Bienvenue dans SecureNote Portable.

            Ce coffre de démonstration ne contient que des textes fictifs. Tout ce que vous y écrivez est chiffré
            dans un seul fichier : titres, contenu, pièces jointes et arborescence.

            À essayer :
              • Ctrl+N  nouvelle note            • Ctrl+S  enregistrer
              • Ctrl+F  rechercher dans la note  • Ctrl+H  remplacer
              • Ctrl+Maj+F  rechercher dans tout le coffre (essayez le mot « cannelle »)
              • Ctrl+G  aller à la ligne         • Ctrl+L  verrouiller le coffre

            La barre d'état, en bas, indique la ligne, la colonne, le nombre de caractères, l'encodage,
            le type de fin de ligne et le zoom.
            """);
        welcome.Pinned = true;

        Add(start, "Sécurité : l'essentiel", """
            1. Le code de récupération affiché à la création du coffre n'est enregistré nulle part.
               Sans lui ni le mot de passe, le coffre est définitivement illisible.
            2. Menu Sécurité › Méthodes de déverrouillage : ajoutez une clé de sécurité (FEITIAN, YubiKey),
               changez le mot de passe ou générez un nouveau code.
            3. Gardez toujours au moins deux méthodes. Un bandeau vous avertit s'il n'en reste qu'une.
            4. Copiez régulièrement le dossier Data\Backups sur un autre support.
            5. Les exports TXT, les PDF sans mot de passe et les pièces jointes extraites ne sont plus chiffrés.
            """);

        Add(start, "Mise en forme et tableaux", """
            # Mise en forme et tableaux

            Cette note est une « note enrichie » : son texte est du **Markdown**, affiché avec sa mise en forme.
            Barre d'outils : **gras** (Ctrl+B), *italique* (Ctrl+I), ~~barré~~, `code`, titres, listes, citations.

            ## Listes
            - une puce
              - une sous-puce
            1. un premier point
            2. un second point
            - [x] une tâche faite
            - [ ] une tâche à faire

            ## Tableau
            | Fruit | Quantité | Prix |
            |:--|--:|--:|
            | Pommes | 12 | 3,50 € |
            | Poires | 8 | 4,20 € |

            Menu Format › Tableau : ajouter ou supprimer des lignes et des colonnes, aligner. Le bouton Aperçu
            affiche le rendu à côté du texte.

            > Les repères (**, #, -, |) restent dans le texte : il s'exporte en TXT tel quel et en PDF avec sa mise en forme.
            """, note => note.Kind = NoteKind.Rich);

        var attachments = Add(start, "Pièces jointes et images", """
            Cette note est une « note enrichie » : elle possède une pièce jointe, visible dans le panneau de droite.

            • Glissez un fichier sur la fenêtre pour l'ajouter à la note ouverte.
            • « Ouvrir » déchiffre le fichier dans Data\Temp sous un nom aléatoire ; il est supprimé au verrouillage.
            • Les programmes et scripts (EXE, BAT, PS1…) ne s'ouvrent jamais depuis l'application.
            • Pour une image, « Placer dans le texte » insère un repère qui fixe sa position dans l'export PDF.
            """, note => note.Kind = NoteKind.Rich);
        var sample = Encoding.UTF8.GetBytes("Fichier d'exemple joint à la note de démonstration.\r\nIl ne contient rien de confidentiel.\r\n");
        session.AddAttachment(attachments.Id, "exemple.txt", new MemoryStream(sample));

        Add(text, "Caractères et encodages", """
            Français : é è ê ë à â ç ù û ô î ï œ Œ « guillemets » … — €
            Autres alphabets : Ελληνικά, Русский, 日本語, العربية

            Menu Encodage :
              • « Convertir vers » garde les mêmes caractères et change l'encodage d'enregistrement.
                Essayez ISO-8859-1 : l'application liste d'abord les caractères qui seraient perdus (€, œ, 日…)
                et ne modifie rien si vous annulez.
              • « Interpréter comme » relit les mêmes octets avec un autre encodage : c'est l'outil pour réparer
                un fichier importé avec le mauvais encodage. Voyez la note « Texte mal décodé ».
            """);

        Add(legacy, "Fichier Windows-1252", """
            Cette note est déclarée en Windows-1252 avec des fins de ligne CRLF, comme un fichier créé par un
            ancien logiciel Windows. Exportez-la en TXT : le fichier produit sera en Windows-1252.
            Prix : 12,50 € — Cœur, œuvre, Noël.
            """, note => { note.EncodingId = EncodingCatalog.Windows1252Id; note.LineEnding = LineEnding.CrLf; });

        Add(legacy, "Fichier Unix (UTF-8, LF)", """
            Cette note utilise des fins de ligne LF, comme un fichier Linux ou macOS.
            La barre d'état affiche « LF ». Le menu Encodage permet de la convertir en CRLF.
            """, note => note.LineEnding = LineEnding.Lf);

        Add(legacy, "Texte mal décodé", """
            Le texte ci-dessous est de l'UTF-8 lu par erreur comme du Windows-1252 :

            Ã©tÃ©, NoÃ«l, cÅ“ur, 10 â‚¬

            Correction : menu Encodage, premier sous-menu (celui qui relit les octets), puis UTF-8.
            Cette note est en Windows-1252 ; ses explications sont volontairement sans accents
            pour rester lisibles avant et apres la correction.
            """, note => note.EncodingId = EncodingCatalog.Windows1252Id);

        Add(recipes, "Pain d'épices", """
            Ingrédients : 250 g de farine, 250 g de miel, 100 ml de lait, 1 œuf,
            1 sachet de levure, cannelle, gingembre, anis, une pincée de sel.

            Faire tiédir le miel avec le lait. Mélanger aux ingrédients secs, ajouter l'œuf.
            Cuire 45 minutes à 160 °C. Attendre le lendemain pour le trancher.
            """);

        Add(recipes, "Compote de pommes", """
            1 kg de pommes, 2 cuillères de sucre, 1 bâton de cannelle, un peu d'eau.
            Cuire 20 minutes à feu doux, retirer la cannelle, écraser à la fourchette.
            """).Favorite = true;

        var draft = Add(recipes, "Brouillon à supprimer", "Cette note est dans la corbeille : menu Carnet › Corbeille… pour la restaurer.");
        c.TrashNote(draft.Id);

        session.MarkCatalogChanged();
        return n;
    }
}
