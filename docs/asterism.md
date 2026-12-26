# Asterism and cat's eye

`Material "chatoyant"` with `"integer families"` is a gem with needles (rutile in sapphire and ruby, silk in chrysoberyl) in one to twelve directions across the cabochon. One family of
parallel fibres gives the line of the cat's eye (and of the tiger's eye); two families a four-rayed star, three at 60 degrees the six-rayed star of a star sapphire.

    Material "chatoyant" "float eta" 1.76 "rgb body" [0.012 0.03 0.11] "float fibre" [ 1 0 0 ] "float fibreroughness" 0.05 "integer families" 3

| parameter | default | meaning |
|---|---|---|
| families | 1 | the number of directions of fibres, 1 to 12 |
| familyspacing | 180 / families | degrees between the directions, about the normal of the surface |
| familyweights | equal | the share of each family |
| fibre, fibreroughness, ... | as chatoyant | the first fibre direction and the rest of the material |

The fibres of the families are the SGGX of the material (each family an ellipsoid of oriented fibres), and the distribution of the normals of the bottom of the stone is their mixture
D(m) = sum w_i D_i(m), the projected area sigma(w) = sum w_i sigma_i(w). Sampling picks a family with the probability w_i sigma_i(wo) / sigma(wo). A ray of the star is the
cone of the reflections of one family: on the cone wo and wi have opposite parts along the fibre and equal parts across it.

Tests (`chatoyant_test.cs`): `Star` (three families: reciprocity, albedo, sampling), `OneFamily` (a mixture of one is the single axis), `Rays` (on the cone of each family the value is more than 20 times that off it).

Scenes (`scenes/asterism`): `asterism_sapphire` (three families), `asterism_ruby`, `asterism_fourray` (two families at 90 degrees), `asterism_cateye` (one family, stretched stone). A point light next to the camera above the stone puts the star at the top of the cabochon.
