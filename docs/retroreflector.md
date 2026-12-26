# Retroreflective sheeting

Two sheets that return the light to its source, as road signs and safety vests do.

    Material "retroprism" "float eta" 1.59 "float tilt" 0 "float dihedral" [ 5 5 5 ] "float aperture" 0.15 "string coating" "none"
    Material "retrobead" "float beadeta" 1.93 "float coverage" 0.65 "spectrum base" [ 400 0.6 700 0.6 ]

## retroprism: cube corners

A plane of cube corners behind a smooth front surface. The front reflects as a dielectric (the glare of the sheet, a delta lobe) and refracts the light into the plastic. The corner is traced
exactly: the three faces are planes with the normals of a cube (axis (1,1,1) turned to the normal of the sheet), `tilt`/`tiltazimuth` cant the cube, `rotation` turns it about the normal, `dihedral`
(arc minutes) gives the three departures of the angles from 90 degrees. For each of the six orders of the faces the entry points are a convex polygon of the opening (the conditions are linear in the entry point and
are clipped as polygons), the area is the share of the sheet that returns the light by that order, and the order's exit direction is the reversed ray (six spots round the source when
the dihedral angles are not 90 degrees). An untilted ideal corner at normal incidence returns 2/3 of the opening, which the tests check, and the share falls with the angle.
Each spot is a Gaussian of the angle with sigma^2 = (0.45 lambda/aperture)^2 + divergence^2 (`aperture` in mm, `divergence` in degrees).
The weight is the share times the Fresnel transmissions in and out; with `coating "none"` each face reflects by total internal reflection (the light that meets a face at less than the critical angle
leaves through the back and is lost); with `"aluminium"` the faces are metal with its complex Fresnel terms. Polarisation is the Mueller matrix of the whole path (refraction in, three reflections with their retardance, refraction out).

## retrobead: glass beads

Spheres of index `beadeta` with a mirror on the back half over a binder. A table of exact 2D traces through the sphere (60000 rays per index and mirror size) gives, for the angle between the way back and
the way in, the power (the Fresnel transmissions of the two refractions) and the angle at the mirror, where the metal Fresnel terms of the mirror are applied. f = (share covered) W(eps)/Omega(eps) / sqrt(cos cos), the
covered share is 1 - exp(-tau/cos), tau = -ln(1 - coverage). The sphere's glare (uniform reflection) and the binder (Lambertian `base`, in the uncovered share) are added. The path stays in one plane through the
centre, so s and p do not mix; the matrix is the Fresnel matrix of that plane.

## Limits

Dispersion is not modelled (the index is that at 550 nm), nor the edges of the beads, nor the light that leaves a prism after one or two reflections (it is lost), nor sheeting colour except the binder of the bead sheet.

Tests (`retroreflector_test.cs`): the aperture of the ideal corner (2/3, six orders, exit along the normal), the ray reversed for any entry direction, the share falling with the angle, the prism and the bead return the light
to the source and keep the energy, Sample_f against f and PDF, the Mueller matrices are finite and have a degree of polarisation of at most 1, the table of the bead.

Scenes (`scenes/retro`): `retro_sheeting` (diffuse white, beads, prism), `retro_angle` (turning from 0 to 70 degrees), `retro_prism` (plain, canted, dihedral errors, aluminised).
