# Glint demo scenes

`scenes/glints` uses the existing glinty NDF (`glinty.md`) on spheres, four values from the left, polarised volpath:

- `glitter_density`: gold, 2e5 / 1e6 / 4e6 / 1.6e7 facets per uv square.
- `glitter_roughness`: silver, facet roughness 0.005 / 0.02 / 0.08 / 0.25 (points of light to a stable sheen).
- `glitter_anisotropy`: brushed gold, `glintanisotropy` 0 / 1 / 2 / 3 (flakes to streaks).
- `snow_sparkle`: a `mix` of white diffuse (75 %) and glinty ice (25 %), 1e5 to 1e8 facets.
- `ice_glints`: clear glinty dielectric (eta 1.31), 1e5 to 1e8 facets.
